using StealthDesk.Contracts;

namespace StealthDesk.Web.Server;

/// <summary>
/// Refuses a hub or relay connection whose <c>Origin</c> isn't the server's own. A browser sends <c>Origin</c> on
/// a WebSocket and won't let a script change it, so a page on a sibling origin (another subdomain or port of the
/// same site) can't open one of these connections with the visitor's session cookie. A request without an
/// <c>Origin</c> is left alone: the agent and other non-browser clients don't send one, and a same-site browser
/// request carries one that matches.
/// </summary>
public sealed class HubOriginValidationMiddleware(RequestDelegate next)
{
  public async Task InvokeAsync(HttpContext context)
  {
    var request = context.Request;
    if (IsGuarded(request.Path)
      && request.Headers.Origin is [{ Length: > 0 } origin, ..]
      && !IsSameOrigin(origin, request))
    {
      context.Response.StatusCode = StatusCodes.Status403Forbidden;
      await context.Response.WriteAsync("This connection may only be opened from the server's own site.");
      return;
    }

    await next(context);
  }

  private static bool IsGuarded(PathString path) =>
    path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments(Routes.Relay, StringComparison.OrdinalIgnoreCase);

  // The forwarded-headers middleware runs first, so the scheme, host and port here are the public ones the
  // browser used, which is what its Origin carries too.
  private static bool IsSameOrigin(string origin, HttpRequest request)
  {
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var sent))
    {
      return false;
    }

    var port = request.Host.Port ?? (string.Equals(request.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80);
    return string.Equals(sent.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
      && string.Equals(sent.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
      && sent.Port == port;
  }
}
