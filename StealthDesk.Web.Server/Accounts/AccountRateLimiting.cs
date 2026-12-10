using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using StealthDesk.Contracts;

namespace StealthDesk.Web.Server.Accounts;

/// <summary>
/// Rate limits on the anonymous account endpoints. One address is capped on how fast it may hit them at all; the
/// endpoints that send mail are capped per target email; and sign-in is capped per address and email together, so no
/// single address can drive a known account into Identity's lockout.
/// </summary>
public static class AccountRateLimiting
{
  // The email peeked from the request body, stashed for the partitioners that run after it.
  private const string EmailItem = "StealthDesk.RateLimit.Email";

  // Case-insensitive, like the account endpoints read their own bodies, so "email" and "Email" both match.
  private static readonly JsonSerializerOptions BodyJson = new(JsonSerializerDefaults.Web);

  public static IServiceCollection AddStealthDeskRateLimiting(this IServiceCollection services, IConfiguration configuration)
  {
    services.AddOptions<AccountRateLimitOptions>()
      .Bind(configuration.GetSection(AccountRateLimitOptions.Section))
      .Validate(x => x.PerAddressPermits > 0, $"{AccountRateLimitOptions.Section}:{nameof(AccountRateLimitOptions.PerAddressPermits)} must be at least 1.")
      .Validate(x => x.PerAddressWindowSeconds > 0, $"{AccountRateLimitOptions.Section}:{nameof(AccountRateLimitOptions.PerAddressWindowSeconds)} must be at least 1.")
      .Validate(x => x.PerEmailPermits > 0, $"{AccountRateLimitOptions.Section}:{nameof(AccountRateLimitOptions.PerEmailPermits)} must be at least 1.")
      .Validate(x => x.PerEmailWindowMinutes > 0, $"{AccountRateLimitOptions.Section}:{nameof(AccountRateLimitOptions.PerEmailWindowMinutes)} must be at least 1.")
      .ValidateOnStart();

    services.AddRateLimiter(limiter =>
    {
      limiter.OnRejected = async (context, token) =>
      {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
          context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
          new { detail = "Too many attempts from here. Please wait a moment and try again." }, token);
      };

      limiter.GlobalLimiter = PartitionedRateLimiter.CreateChained(AddressLimiter(), EmailLimiter());
    });

    return services;
  }

  /// <summary>Peeks the email out of the request body before the limiters run, and runs them.</summary>
  public static IApplicationBuilder UseStealthDeskRateLimiting(this WebApplication app)
  {
    app.Use(async (context, next) =>
    {
      // A chunked request carries no Content-Length, so the body is peeked whenever the path is one that names an
      // email, skipped only when a length is given and it is too large to be one of these small JSON bodies.
      if (Options(context) is not null && HttpMethods.IsPost(context.Request.Method) && CarriesEmail(context.Request.Path)
        && context.Request.ContentLength is null or < 64 * 1024)
      {
        context.Request.EnableBuffering();
        try
        {
          var body = await JsonSerializer.DeserializeAsync<EmailOnly>(context.Request.Body, BodyJson, context.RequestAborted);
          if (!string.IsNullOrWhiteSpace(body?.Email))
          {
            context.Items[EmailItem] = body.Email.Trim().ToLowerInvariant();
          }
        }
        catch (JsonException)
        {
          // A malformed body is the endpoint's problem to report, not the limiter's.
        }

        context.Request.Body.Position = 0;
      }

      await next();
    });
    app.UseRateLimiter();
    return app;
  }

  private static PartitionedRateLimiter<HttpContext> AddressLimiter() =>
    PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
      var options = Options(context);
      if (options is null || !Guarded(context.Request.Path))
      {
        return RateLimitPartition.GetNoLimiter(string.Empty);
      }

      var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
      return RateLimitPartition.GetFixedWindowLimiter($"addr:{address}", _ => new FixedWindowRateLimiterOptions
      {
        PermitLimit = options.PerAddressPermits,
        Window = TimeSpan.FromSeconds(options.PerAddressWindowSeconds),
        QueueLimit = 0,
      });
    });

  private static PartitionedRateLimiter<HttpContext> EmailLimiter() =>
    PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
      var options = Options(context);
      if (options is null || context.Items[EmailItem] is not string email)
      {
        return RateLimitPartition.GetNoLimiter(string.Empty);
      }

      var path = context.Request.Path;
      if (SendsMail(path))
      {
        return RateLimitPartition.GetFixedWindowLimiter($"mail:{email}", _ => new FixedWindowRateLimiterOptions
        {
          PermitLimit = options.PerEmailPermits,
          Window = TimeSpan.FromMinutes(options.PerEmailWindowMinutes),
          QueueLimit = 0,
        });
      }

      if (IsLogin(path))
      {
        // Keep sign-ins per address and email below Identity's lockout threshold, so one address can't rack up enough
        // failures to lock a known account out while the real user, on their own address, keeps a separate budget.
        var lockout = context.RequestServices.GetRequiredService<IOptions<IdentityOptions>>().Value.Lockout;
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"login:{address}:{email}", _ => new FixedWindowRateLimiterOptions
        {
          PermitLimit = Math.Max(1, lockout.MaxFailedAccessAttempts - 1),
          Window = lockout.DefaultLockoutTimeSpan,
          QueueLimit = 0,
        });
      }

      return RateLimitPartition.GetNoLimiter(string.Empty);
    });

  private static AccountRateLimitOptions? Options(HttpContext context)
  {
    var options = context.RequestServices.GetRequiredService<IOptionsMonitor<AccountRateLimitOptions>>().CurrentValue;
    return options.Enabled ? options : null;
  }

  // The anonymous account endpoints a flooding address is held back from. /me, /settings, /sign-out and token refresh
  // are left out: they are either the signed-in user's own or called often by the running app.
  private static bool Guarded(PathString path) =>
    IsLogin(path) || SendsMail(path)
    || EndsWith(path, "/register") || EndsWith(path, "/resetPassword")
    || path.Equals(Routes.AcceptInvite, StringComparison.OrdinalIgnoreCase);

  private static bool CarriesEmail(PathString path) =>
    IsLogin(path) || SendsMail(path) || EndsWith(path, "/resetPassword")
    || path.Equals(Routes.AcceptInvite, StringComparison.OrdinalIgnoreCase);

  private static bool SendsMail(PathString path) =>
    EndsWith(path, "/forgotPassword") || EndsWith(path, "/resendConfirmationEmail");

  private static bool IsLogin(PathString path) => EndsWith(path, "/login");

  private static bool EndsWith(PathString path, string suffix) =>
    path.StartsWithSegments(Routes.Auth, StringComparison.OrdinalIgnoreCase)
    && (path.Value?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ?? false);

  private sealed record EmailOnly(string? Email);
}
