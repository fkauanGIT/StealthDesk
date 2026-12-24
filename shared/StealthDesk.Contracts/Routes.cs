namespace StealthDesk.Contracts;

/// <summary>Paths shared by the server and its clients.</summary>
public static class Routes
{
  public const string AgentGateway = "/hubs/agent";
  public const string Dashboard = "/hubs/dashboard";

  /// <summary>The WebSocket relay remote control streams go through: <see cref="Relay.RelayConnection"/>.</summary>
  public const string Relay = "/relay";

  public const string Devices = "/api/v1/devices";
  public static string Device(Guid id) => $"{Devices}/{id}";
  public static string DeviceDesktopPreview(Guid id) => $"{Device(id)}/desktop-preview";
  public static string DeviceFiles(Guid id, string path) => $"{Device(id)}/files?path={Uri.EscapeDataString(path)}";
  public static string DeviceFileDownload(Guid id, string path) => $"{Device(id)}/files/download?path={Uri.EscapeDataString(path)}";
  public static string DeviceFileUpload(Guid id, string directoryPath, string fileName, bool overwrite) =>
    $"{Device(id)}/files/upload?path={Uri.EscapeDataString(directoryPath)}&fileName={Uri.EscapeDataString(fileName)}&overwrite={overwrite}";
  public static string DeviceCreateDirectory(Guid id, string directoryPath, string name) =>
    $"{Device(id)}/files/directories?path={Uri.EscapeDataString(directoryPath)}&name={Uri.EscapeDataString(name)}";
  public static string DeviceDeleteFile(Guid id, string path) =>
    $"{Device(id)}/files?path={Uri.EscapeDataString(path)}";
  public static string DevicePower(Guid id, Devices.PowerAction action) => $"{Device(id)}/power?action={action}";
  public static string DeviceUpdateRetry(Guid id) => $"{Device(id)}/update/retry";
  public static string DeviceWake(Guid id) => $"{Device(id)}/wake";
  public static string DeviceLogs(Guid id) => $"{Device(id)}/logs";
  public static string DeviceLogDownload(Guid id, string fileName) => $"{Device(id)}/logs/download?fileName={Uri.EscapeDataString(fileName)}";
  public const string ServerVersion = "/api/internal/version/server";

  /// <summary>A tenant's authorization change log (<c>?tenantId=</c>), and the server's own entries.</summary>
  public const string AuthorizationLogs = "/api/v1/authorization-logs";
  public const string ServerAuthorizationLogs = "/api/v1/authorization-logs/server";

  /// <summary>A tenant's users (<c>?tenantId=</c>).</summary>
  public const string Users = "/api/v1/users";
  public static string User(Guid id) => $"{Users}/{id}";
  public static string UserPasswordReset(Guid id) => $"{Users}/{id}/reset-password";

  /// <summary>Permission assignments (<c>?tenantId=</c>), the catalog and presets that grant them, and checks.</summary>
  public const string PermissionAssignments = "/api/v1/permission-assignments";
  public static string PermissionAssignment(Guid id) => $"{PermissionAssignments}/{id}";
  public const string PermissionAssignmentsBatchDelete = "/api/v1/permission-assignments/batch-delete";
  public const string PermissionCatalog = "/api/v1/permission-assignments/catalog";
  public const string PermissionPresets = "/api/v1/permission-assignments/presets";
  public const string ApplyPermissionPresets = "/api/v1/permission-assignments/presets/apply";
  public static string EffectivePermission(Guid principalId) => $"/api/v1/effective-permissions/{principalId}";

  /// <summary>The signed-in user's personal access tokens, and another user's for administrators.</summary>
  public const string PersonalAccessTokens = "/api/v1/personal-access-tokens";
  public static string PersonalAccessToken(Guid id) => $"{PersonalAccessTokens}/{id}";
  public static string UserPersonalAccessTokens(Guid userId) => $"{Users}/{userId}/personal-access-tokens";
  public static string UserPersonalAccessToken(Guid userId, Guid id) => $"{Users}/{userId}/personal-access-tokens/{id}";

  /// <summary>A tenant's service accounts (<c>?tenantId=</c>), the server's, and their credentials.</summary>
  public const string ServiceAccounts = "/api/v1/service-accounts";
  public const string ServerServiceAccounts = "/api/v1/service-accounts/server";
  public static string ServiceAccount(string accounts, Guid id) => $"{accounts}/{id}";
  public static string ServiceAccountCredentials(string accounts, Guid id) => $"{accounts}/{id}/credentials";
  public static string ServiceAccountCredential(string accounts, Guid id, Guid credentialId) => $"{accounts}/{id}/credentials/{credentialId}";
  public static string ServiceAccountCredentialPurge(string accounts, Guid id, Guid credentialId) => $"{accounts}/{id}/credentials/{credentialId}/purge";

  /// <summary>The server's tenants, for its administrators.</summary>
  public const string Tenants = "/api/v1/tenants";
  public static string Tenant(Guid id) => $"{Tenants}/{id}";

  /// <summary>The alert every signed-in user sees, and checking that email goes out.</summary>
  public const string ServerAlert = "/api/v1/server/alert";
  public const string ServerTestEmail = "/api/v1/server/test-email";

  /// <summary>A tenant's settings (<c>?tenantId=</c>), and what install commands use from them.</summary>
  public const string TenantSettings = "/api/v1/tenant-settings";
  public static string TenantSetting(string name) => $"{TenantSettings}/{Uri.EscapeDataString(name)}";
  public const string DeploymentOptions = "/api/v1/deployment-options";

  /// <summary>The Windows agent build, for anyone: a machine being installed has no account on the server.</summary>
  public const string WindowsAgentDownload = "/downloads/agent/windows";
  public const string WindowsAgentSignature = "/downloads/agent/windows/signature";

  /// <summary>A tenant's installer keys (<c>?tenantId=</c>), and the installs made with each.</summary>
  public const string InstallerKeys = "/api/v1/installer-keys";
  public static string InstallerKey(Guid id) => $"{InstallerKeys}/{id}";
  public static string InstallerKeyUsages(Guid id) => $"{InstallerKeys}/{id}/usages";

  /// <summary>A tenant's getting-started progress (<c>?tenantId=</c>), for the devices page's onboarding.</summary>
  public const string Onboarding = "/api/v1/onboarding";

  /// <summary>A tenant's device groups (<c>?tenantId=</c>) and their devices.</summary>
  public const string DeviceGroups = "/api/v1/device-groups";
  public static string DeviceGroup(Guid id) => $"{DeviceGroups}/{id}";
  public static string DeviceGroupMembers(Guid id) => $"{DeviceGroups}/{id}/members";

  /// <summary>A tenant's user groups (<c>?tenantId=</c>) and their members.</summary>
  public const string UserGroups = "/api/v1/user-groups";
  public static string UserGroup(Guid id) => $"{UserGroups}/{id}";
  public static string UserGroupMembers(Guid id) => $"{UserGroups}/{id}/members";

  /// <summary>A tenant's pending invites (<c>?tenantId=</c>); accepting one needs no session.</summary>
  public const string Invites = "/api/v1/invites";
  public static string Invite(Guid id) => $"{Invites}/{id}";
  public const string AcceptInvite = "/api/invites/accept";

  /// <summary>The web client's page an invite link opens, followed by the activation code.</summary>
  public const string InviteConfirmationPage = "invite-confirmation";

  /// <summary>ASP.NET Core Identity's account endpoints: /register, /login, /refresh, /manage/info and the rest.</summary>
  public const string Auth = "/api/auth";
  public const string CurrentUser = "/api/auth/me";
  public const string SignOut = "/api/auth/sign-out";
  public const string AuthSettings = "/api/auth/settings";

  /// <summary>The signed-in user's own account.</summary>
  public const string Account = "/api/account";
  public const string AccountProfile = "/api/account/profile";
  public const string AccountPassword = "/api/account/password";
  public const string AccountTheme = "/api/account/theme";
  public const string AccountNotifyOnRemoteControl = "/api/account/notify-on-remote-control";
  public const string AccountPasswordSet = "/api/account/password/set";
  public const string AccountPersonalData = "/api/account/personal-data";
  public const string AccountDeletion = "/api/account/delete";
  public const string TwoFactor = "/api/account/two-factor";
  public const string TwoFactorEnable = "/api/account/two-factor/enable";
  public const string TwoFactorDisable = "/api/account/two-factor/disable";
  public const string Authenticator = "/api/account/two-factor/authenticator";
  public const string AuthenticatorReset = "/api/account/two-factor/authenticator/reset";
  public const string RecoveryCodes = "/api/account/two-factor/recovery-codes";
  public const string ForgetBrowser = "/api/account/two-factor/forget-browser";
  public const string Passkeys = "/api/account/passkeys";
  public const string PasskeyCreationOptions = "/api/account/passkeys/creation-options";
  public static string Passkey(string id) => $"{Passkeys}/{id}";

  /// <summary>The second sign-in step, after /login answered that the account needs two-factor.</summary>
  public const string SignInTwoFactor = "/api/auth/two-factor";
  public const string SignInRecoveryCode = "/api/auth/recovery-code";

  /// <summary>Signing in with a passkey: the challenge first, then what the authenticator signed.</summary>
  public const string SignInPasskey = "/api/auth/passkey";
  public const string PasskeyRequestOptions = "/api/auth/passkey/request-options";

  /// <summary>Signing in with Microsoft or GitHub. The browser goes to these addresses; they aren't fetched.</summary>
  public static string ExternalSignIn(string provider) => $"/api/auth/external/{provider}";
  public const string ExternalCallback = "/api/auth/external/callback";
  public const string PendingExternalLogin = "/api/auth/external/pending";
  public const string ExternalRegistration = "/api/auth/external/register";

  public const string Logins = "/api/account/logins";
  public static string LinkLogin(string provider) => $"/api/account/logins/link/{provider}";
  public const string LinkLoginCallback = "/api/account/logins/link-callback";
  public static string Login(string provider, string providerKey) => $"/api/account/logins/{provider}/{Uri.EscapeDataString(providerKey)}";
}
