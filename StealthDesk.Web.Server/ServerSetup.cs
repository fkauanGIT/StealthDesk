using StealthDesk.Web.Server.ServiceAccounts;
using Microsoft.AspNetCore.Identity;
using StealthDesk.Core.Security;
using StealthDesk.Web.Server.Accounts;
using StealthDesk.Web.Server.AgentDownloads;
using StealthDesk.Web.Server.AuthorizationLogs;
using StealthDesk.Web.Server.Bootstrap;
using StealthDesk.Web.Server.Configuration;
using StealthDesk.Web.Server.Email;
using StealthDesk.Observability;
using StealthDesk.Web.Server.Dashboard;
using StealthDesk.Web.Server.DeviceGroups;
using StealthDesk.Web.Server.Devices;
using StealthDesk.Web.Server.Gateway;
using StealthDesk.Contracts.Agents;
using StealthDesk.Web.Server.InstallerKeys;
using StealthDesk.Web.Server.Onboarding;
using StealthDesk.Web.Server.KeyProtection;
using StealthDesk.Web.Server.TenantSettings;
using StealthDesk.Web.Server.Tenants;
using StealthDesk.Web.Server.Terminal;
using StealthDesk.Web.Server.Invites;
using StealthDesk.Web.Server.UserGroups;
using StealthDesk.Web.Server.Permissions;
using StealthDesk.Web.Server.PersonalAccessTokens;
using StealthDesk.Web.Server.Relay;
using StealthDesk.Web.Server.RemoteControl;
using StealthDesk.Web.Server.ReverseProxy;
using StealthDesk.Web.Server.Users;

namespace StealthDesk.Web.Server;

public static class ServerSetup
{
  public static WebApplicationBuilder AddStealthDeskServer(this WebApplicationBuilder builder)
  {
    builder.AddStealthDeskConfiguration();
    builder.AddObservability(ServiceNames.Server);
    builder.AddStealthDeskDatabase();
    builder.AddStealthDeskAccounts();
    builder.AddStealthDeskDataProtection();
    builder.AddStealthDeskEmail();
    builder.AddStealthDeskReverseProxy();
    builder.AddStealthDeskAgentDownloads();
    builder.Services.AddStealthDeskRateLimiting(builder.Configuration);

    builder.Services.AddOptions<GatewayOptions>()
      .Bind(builder.Configuration.GetSection(GatewayOptions.Section))
      .Validate(x => x.ClockTolerance is null || x.ClockTolerance > TimeSpan.Zero, $"{GatewayOptions.Section}:{nameof(GatewayOptions.ClockTolerance)} must be longer than zero, or empty to turn the check off.")
      .Validate(x => x.AgentCallTimeout > TimeSpan.Zero, $"{GatewayOptions.Section}:{nameof(GatewayOptions.AgentCallTimeout)} must be longer than zero.")
      .ValidateOnStart();
    builder.Services.AddOptions<RelayOptions>()
      .Bind(builder.Configuration.GetSection(RelayOptions.Section))
      .Validate(x => x.TicketLifetime > TimeSpan.Zero, $"{RelayOptions.Section}:{nameof(RelayOptions.TicketLifetime)} must be longer than zero.")
      .Validate(x => x.PartnerTimeout > TimeSpan.Zero, $"{RelayOptions.Section}:{nameof(RelayOptions.PartnerTimeout)} must be longer than zero.")
      .Validate(x => x.MaxMessageBytes > 0, $"{RelayOptions.Section}:{nameof(RelayOptions.MaxMessageBytes)} must be more than zero.")
      .ValidateOnStart();
    builder.Services.AddOptions<RemoteControlOptions>()
      .Bind(builder.Configuration.GetSection(RemoteControlOptions.Section));
    builder.Services.AddOptions<FileManagerOptions>()
      .Bind(builder.Configuration.GetSection(FileManagerOptions.Section))
      .Validate(x => x.MaxDownloadSizeBytes > 0, $"{FileManagerOptions.Section}:{nameof(FileManagerOptions.MaxDownloadSizeBytes)} must be more than zero.")
      .ValidateOnStart();
    builder.Services.AddSingleton<IFileTransfers, FileTransfers>();
    builder.Services.AddSingleton<RelaySessions>();
    builder.Services.AddSingleton<IRelaySessions>(provider => provider.GetRequiredService<RelaySessions>());
    // Above the 32 KB default: a desktop preview's picture, answered over this same gateway, is usually bigger.
    builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 4 * 1024 * 1024).AddMessagePackProtocol();
    // SignalR logs every hub call with its arguments below Information: what is typed in a terminal, passwords
    // included, and what commands print. Added after the configuration's rules, so turning Debug on can't reach it.
    builder.Logging.AddFilter("Microsoft.AspNetCore.SignalR.Internal.DefaultHubDispatcher", level => level >= LogLevel.Information);

    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IMessageSigner, MessageSigner>();
    builder.Services.AddScoped<IDeviceRegistry, DeviceRegistry>();
    builder.Services.AddScoped<IDeviceAccess, DeviceAccess>();
    builder.Services.AddScoped<IAgentCalls, AgentCalls>();
    builder.Services.AddSingleton<ITerminalRelay, TerminalRelay>();
    builder.Services.AddSingleton<IRemoteControlSessions, RemoteControlSessions>();
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<IPasswordHasher<PersonalAccessTokenRecord>, PasswordHasher<PersonalAccessTokenRecord>>();
    builder.Services.AddScoped<PersonalAccessTokenService>();
    builder.Services.AddSingleton<IPasswordHasher<ServiceAccountCredentialRecord>, PasswordHasher<ServiceAccountCredentialRecord>>();
    builder.Services.AddScoped<ServiceAccountService>();
    builder.Services.AddOptions<ServiceAccountOptions>()
      .Bind(builder.Configuration.GetSection(ServiceAccountOptions.Section))
      .Validate(x => x.AuthFailureLimit > 0, $"{ServiceAccountOptions.Section}:{nameof(ServiceAccountOptions.AuthFailureLimit)} must be at least 1.")
      .Validate(x => x.AuthFailureWindowMinutes > 0, $"{ServiceAccountOptions.Section}:{nameof(ServiceAccountOptions.AuthFailureWindowMinutes)} must be at least 1.")
      .ValidateOnStart();
    BootstrapOptions.AddTo(builder.Services, builder.Configuration);
    builder.Services.AddScoped<ServerBootstrap>();
    builder.Services.AddSingleton<ServiceAccountCredentialCleanup>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ServiceAccountCredentialCleanup>());
    builder.Services.AddSingleton<IPasswordHasher<InstallerKeyRecord>, PasswordHasher<InstallerKeyRecord>>();
    builder.Services.AddSingleton<InstallerKeyLocks>();
    builder.Services.AddScoped<InstallerKeyService>();
    // Any number is valid here (zero or less keeps everything), but a value that isn't one still stops the server.
    builder.Services.AddOptions<InstallerKeyOptions>().Bind(builder.Configuration.GetSection(InstallerKeyOptions.Section)).ValidateOnStart();
    builder.Services.AddSingleton<InstallerKeyUsageCleanup>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<InstallerKeyUsageCleanup>());
    builder.Services.AddScoped<TenantSettingService>();
    builder.Services.AddScoped<TenantService>();
    builder.Services.AddOptions<TenantDefaultsOptions>()
      .Bind(builder.Configuration.GetSection(TenantDefaultsOptions.Section))
      .Validate(x => InstanceNames.Validate(x.InstanceName) is null, $"{TenantDefaultsOptions.Section}:{nameof(TenantDefaultsOptions.InstanceName)} isn't a valid agent instance name.")
      .ValidateOnStart();
    builder.Services.AddScoped<ReportProcessor>();
    builder.Services.AddSingleton<IDeviceNotifier, DeviceNotifier>();

    builder.Services.AddOptions<AuthorizationLogOptions>().Bind(builder.Configuration.GetSection(AuthorizationLogOptions.Section)).ValidateOnStart();
    builder.Services.AddSingleton<IAuthorizationChangeFactory, AuthorizationChangeFactory>();
    builder.Services.AddSingleton<AuthorizationLogCleanup>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<AuthorizationLogCleanup>());

    return builder;
  }

  public static WebApplication MapStealthDesk(this WebApplication app)
  {
    // The web client's files, under their own names and the fingerprinted names its import map points to.
    app.MapStaticAssets();
    app.MapHealthEndpoints();
    app.MapAccountEndpoints();
    app.MapManageEndpoints();
    app.MapTwoFactorEndpoints();
    app.MapPasskeyEndpoints();
    app.MapExternalLoginEndpoints();
    app.MapDeviceEndpoints();
    app.MapAuthorizationLogEndpoints();
    app.MapUserEndpoints();
    app.MapInviteEndpoints();
    app.MapUserGroupEndpoints();
    app.MapDeviceGroupEndpoints();
    app.MapPermissionAssignmentEndpoints();
    app.MapPersonalAccessTokenEndpoints();
    app.MapServiceAccountEndpoints();
    app.MapInstallerKeyEndpoints();
    app.MapOnboardingEndpoints();
    app.MapTenantSettingEndpoints();
    app.MapAgentDownloadEndpoints();
    app.MapServerAdministrationEndpoints();
    // Needs a signed-in caller: the exact version tells an anonymous scanner which servers are unpatched, and the web
    // client never reads it before sign-in. Any signed-in user may see it, so it names no permission.
    app.MapGet(Routes.ServerVersion, () => typeof(ServerSetup).Assembly.GetName().Version?.ToString() ?? "unknown")
      .RequireAuthorization()
      .NoPermission("The server version is shown to any signed-in user.");
    app.MapHub<AgentGatewayHub>(Routes.AgentGateway);
    app.MapHub<DashboardHub>(Routes.Dashboard);
    app.MapRelay();

    // Any other path is a page of the web app, but an unknown API or hub path is an error, not a page.
    app.MapFallback("/api/{**path}", () => Results.NotFound()).AllowAnonymous();
    app.MapFallback("/hubs/{**path}", () => Results.NotFound()).AllowAnonymous();
    app.MapFallbackToFile("index.html");
    return app;
  }
}
