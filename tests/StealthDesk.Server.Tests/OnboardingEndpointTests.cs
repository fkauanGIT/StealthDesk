using System.Net;
using System.Net.Http.Json;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Accounts;
using StealthDesk.Contracts.InstallerKeys;
using StealthDesk.Contracts.Onboarding;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Server.Tests.Infrastructure;
using StealthDesk.Web.Server.Persistence;

namespace StealthDesk.Server.Tests;

/// <summary>
/// The devices page's getting-started status: each step turns done at the first real sign of it, and the owner's own
/// registration presets don't count as having decided who can do what.
/// </summary>
public class OnboardingEndpointTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task AFreshTenant_HasNoStepsDone()
  {
    using var server = ServerHost.InMemory();
    var (admin, tenant) = await RegisterAsync(server, "admin@example.com");

    var status = await StatusAsync(admin, tenant);

    Assert.False(status.HasDevice);
    Assert.False(status.HasTeam);
    Assert.False(status.HasPermissions);
    Assert.Equal(0, status.DoneCount);
  }

  [Fact]
  public async Task AnInstallerKey_TicksOffTheDeviceStep()
  {
    using var server = ServerHost.InMemory();
    var (admin, tenant) = await RegisterAsync(server, "admin@example.com");

    await admin.PostAsJsonAsync($"{Routes.InstallerKeys}?tenantId={tenant}", new CreateInstallerKeyRequest(InstallerKeyType.Persistent, "Lab"), Cancel);

    var status = await StatusAsync(admin, tenant);
    Assert.True(status.HasDevice);
    Assert.False(status.HasTeam);
    Assert.False(status.HasPermissions);
  }

  [Fact]
  public async Task APendingInvite_TicksOffTheTeamStep()
  {
    using var server = ServerHost.InMemory();
    var (admin, tenant) = await RegisterAsync(server, "admin@example.com");

    await server.WithDbAsync(async db =>
    {
      db.TenantInvites.Add(new TenantInviteRecord
      {
        Id = Guid.NewGuid(),
        TenantId = tenant,
        InviteeEmail = "teammate@example.com",
        ActivationCode = "abc123",
      });
      return await db.SaveChangesAsync();
    });

    var status = await StatusAsync(admin, tenant);
    Assert.True(status.HasTeam);
    Assert.False(status.HasDevice);
    Assert.False(status.HasPermissions);
  }

  [Fact]
  public async Task AccessGivenToSomeoneElse_TicksOffThePermissionsStep()
  {
    using var server = ServerHost.InMemory();
    var (admin, tenant) = await RegisterAsync(server, "admin@example.com");

    // A second principal with any assignment: the owner's own presets alone must not tick this step.
    await server.WithDbAsync(async db =>
    {
      db.PermissionAssignments.Add(new PermissionAssignmentRecord
      {
        Id = Guid.NewGuid(),
        PrincipalKind = PermissionPrincipalKind.User,
        PrincipalId = Guid.NewGuid(),
        Permission = PermissionNames.DeviceRead,
        Effect = PermissionEffect.Allow,
        ScopeKind = PermissionScopeKind.Tenant,
        ScopeId = tenant,
        OwningTenantId = tenant,
      });
      return await db.SaveChangesAsync();
    });

    var status = await StatusAsync(admin, tenant);
    Assert.True(status.HasPermissions);
    Assert.False(status.HasDevice);
    Assert.False(status.HasTeam);
  }

  private static async Task<OnboardingStatus> StatusAsync(HttpClient client, Guid tenant) =>
    (await client.GetFromJsonAsync<OnboardingStatus>($"{Routes.Onboarding}?tenantId={tenant}", Cancel))!;

  private static async Task<(HttpClient Client, Guid TenantId)> RegisterAsync(ServerHost server, string email)
  {
    using var anonymous = TestAccounts.Client(server);
    var response = await anonymous.PostAsJsonAsync($"{Routes.Auth}/register", new { email, password = TestAccounts.Password }, Cancel);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var client = await ClientForAsync(server, email);
    return (client, (await client.GetFromJsonAsync<CurrentUser>(Routes.CurrentUser, Cancel))!.TenantId);
  }

  private static async Task<HttpClient> ClientForAsync(ServerHost server, string email)
  {
    var client = TestAccounts.Client(server);
    client.DefaultRequestHeaders.Add("Cookie", await TestAccounts.SignInForCookieAsync(server, email));
    return client;
  }
}
