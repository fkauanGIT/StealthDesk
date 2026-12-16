using System.Net;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>Asking a device's agent to retry a failed update: refused without <c>device.update.manage</c>.</summary>
public class DeviceUpdateRetryEndpointTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task WithoutThePermission_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server);
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "nobody@example.com", (_, _) => Task.CompletedTask);

    var response = await client.PostAsync(Routes.DeviceUpdateRetry(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task AnUnknownDevice_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var client = await ClientForAsync(server, "tech@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceUpdateManage, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.PostAsync(Routes.DeviceUpdateRetry(Guid.NewGuid()), content: null, Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task WithThePermission_TheAgentIsAsked_ToRetry()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var recorder = new RetryRecordingAgent();
    await using var agent = await TestAgent.ConnectAsync(server, callbacks: recorder);
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceUpdateManage, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.PostAsync(Routes.DeviceUpdateRetry(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(1, recorder.Asked);
  }

  [Fact]
  public async Task WithThePermission_WhenTheAgentRefuses_IsAConflict()
  {
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server); // a plain RefusingAgent refuses RetryUpdate
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech-refuse@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceUpdateManage, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.PostAsync(Routes.DeviceUpdateRetry(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
  }

  private static async Task<HttpClient> ClientForAsync(ServerHost server, string email, Func<ServerHost, UserRecord, Task> grant)
  {
    await grant(server, await TestAccounts.CreateUserAsync(server, email));
    var client = TestAccounts.Client(server);
    client.DefaultRequestHeaders.Add("Cookie", await TestAccounts.SignInForCookieAsync(server, email));
    return client;
  }

  /// <summary>An agent that accepts a retry request and counts how often it was asked.</summary>
  private sealed class RetryRecordingAgent : RefusingAgent
  {
    public int Asked { get; private set; }

    public override Task<GatewayReply<bool>> RetryUpdate(CancellationToken cancellationToken)
    {
      Asked++;
      return Task.FromResult(GatewayReply.Accept(true));
    }
  }
}
