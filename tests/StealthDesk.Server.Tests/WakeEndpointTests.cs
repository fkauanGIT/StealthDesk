using System.Diagnostics;
using System.Net;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>Waking an offline device over the network: refused without <c>device.wake.send</c>.</summary>
public class WakeEndpointTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;
  private const string SharedIp = "203.0.113.9";
  private const string TargetMac = "00155D012345";

  [Fact]
  public async Task WithoutThePermission_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "nobody@example.com");
    var deviceId = await OfflineTargetAsync(server, user.TenantId);
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task AnUnknownDevice_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(Guid.NewGuid()), content: null, Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task WithoutAKnownMacAddress_IsAConflict()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var deviceId = Guid.NewGuid();
    await server.WithDbAsync(db =>
    {
      db.Devices.Add(new DeviceRecord { Id = deviceId, TenantId = user.TenantId, Name = "NO-MAC", PublicIpV4 = SharedIp });
      return db.SaveChangesAsync();
    });
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
  }

  [Fact]
  public async Task WithoutAKnownPublicAddress_IsAConflict()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var deviceId = Guid.NewGuid();
    await server.WithDbAsync(db =>
    {
      db.Devices.Add(new DeviceRecord { Id = deviceId, TenantId = user.TenantId, Name = "NO-IP", MacAddresses = [TargetMac] });
      return db.SaveChangesAsync();
    });
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
  }

  [Fact]
  public async Task WithNoOnlineDeviceOnTheSameNetwork_IsAConflict()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var deviceId = await OfflineTargetAsync(server, user.TenantId);
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
  }

  [Fact]
  public async Task WithAnOnlineNeighbor_AsksItToBroadcastTheTargetsMacAddress()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var deviceId = await OfflineTargetAsync(server, user.TenantId);
    var recorder = new WakeRecordingAgent();
    var neighborId = Guid.NewGuid();
    await using var neighbor = await TestAgent.ConnectAsync(server, callbacks: recorder);
    Assert.True((await neighbor.ReportAsync(TestAgent.Report(neighborId, "NEIGHBOR-PC"))).Accepted);
    await server.WithDbAsync(async db =>
    {
      var device = await db.Devices.FirstAsync(x => x.Id == neighborId);
      device.TenantId = user.TenantId;
      device.PublicIpV4 = SharedIp;
      return await db.SaveChangesAsync();
    });
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal([TargetMac], recorder.Requested);
  }

  [Fact]
  public async Task WhenEveryNeighborRefuses_IsAConflict()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);
    var deviceId = await OfflineTargetAsync(server, user.TenantId);
    var neighborId = Guid.NewGuid();
    // A plain RefusingAgent refuses SendWakePacket, same as it refuses everything else.
    await using var neighbor = await TestAgent.ConnectAsync(server);
    Assert.True((await neighbor.ReportAsync(TestAgent.Report(neighborId, "NEIGHBOR-PC"))).Accepted);
    await server.WithDbAsync(async db =>
    {
      var device = await db.Devices.FirstAsync(x => x.Id == neighborId);
      device.TenantId = user.TenantId;
      device.PublicIpV4 = SharedIp;
      return await db.SaveChangesAsync();
    });
    var client = await SignedInAsync(server, user.Email!);

    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
  }

  [Fact]
  public async Task AnUnresponsiveNeighbor_DoesNotCostOneTimeoutPerMacAddress()
  {
    // The target has several MAC addresses and one of two online neighbors never answers. The request must still
    // finish in about one agent-call timeout: all of a target's addresses go in a single call per neighbor, and the
    // neighbors are asked at once. Serially, one MAC at a time through the deaf neighbor, this would be 5 x 2s.
    var timeout = TimeSpan.FromSeconds(2);
    using var server = (await ServerHost.OnPostgresAsync()).With("Gateway:AgentCallTimeout", "00:00:02");
    var user = await TestAccounts.CreateUserAsync(server, "tech@example.com");
    await TestPermissions.AssignAsync(server, user, PermissionNames.DeviceWakeSend, PermissionScopeKind.Tenant, user.TenantId);

    string[] macs = ["00155D012345", "00155D019999", "00155D01AAAA", "00155D01BBBB", "00155D01CCCC"];
    var deviceId = Guid.NewGuid();
    await server.WithDbAsync(db =>
    {
      db.Devices.Add(new DeviceRecord { Id = deviceId, TenantId = user.TenantId, Name = "TARGET-PC", MacAddresses = macs, PublicIpV4 = SharedIp });
      return db.SaveChangesAsync();
    });

    var deaf = new SilentWakeAgent();
    var recorder = new WakeRecordingAgent();
    await using var deafNeighbor = await TestAgent.ConnectAsync(server, callbacks: deaf);
    await using var liveNeighbor = await TestAgent.ConnectAsync(server, callbacks: recorder);
    var deafId = Guid.NewGuid();
    var liveId = Guid.NewGuid();
    Assert.True((await deafNeighbor.ReportAsync(TestAgent.Report(deafId, "DEAF-PC"))).Accepted);
    Assert.True((await liveNeighbor.ReportAsync(TestAgent.Report(liveId, "LIVE-PC"))).Accepted);
    await server.WithDbAsync(async db =>
    {
      foreach (var neighbor in await db.Devices.Where(x => x.Id == deafId || x.Id == liveId).ToListAsync())
      {
        neighbor.TenantId = user.TenantId;
        neighbor.PublicIpV4 = SharedIp;
      }
      return await db.SaveChangesAsync();
    });
    var client = await SignedInAsync(server, user.Email!);

    var watch = Stopwatch.StartNew();
    var response = await client.PostAsync(Routes.DeviceWake(deviceId), content: null, Cancel);
    watch.Stop();
    deaf.Release();

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.True(deaf.WasCalled, "The unresponsive neighbor was never asked.");
    // The live neighbor is asked once, carrying every address — not one call per MAC.
    Assert.Equal(macs, recorder.Requested);
    Assert.True(watch.Elapsed < 3 * timeout, $"Waking took {watch.Elapsed.TotalSeconds:0.0}s, more than about one timeout.");
  }

  private static async Task<Guid> OfflineTargetAsync(ServerHost server, Guid tenant)
  {
    var deviceId = Guid.NewGuid();
    await server.WithDbAsync(db =>
    {
      db.Devices.Add(new DeviceRecord { Id = deviceId, TenantId = tenant, Name = "TARGET-PC", MacAddresses = [TargetMac], PublicIpV4 = SharedIp });
      return db.SaveChangesAsync();
    });

    return deviceId;
  }

  private static async Task<HttpClient> SignedInAsync(ServerHost server, string email)
  {
    var client = TestAccounts.Client(server);
    client.DefaultRequestHeaders.Add("Cookie", await TestAccounts.SignInForCookieAsync(server, email));
    return client;
  }

  /// <summary>An agent that accepts any wake packet and remembers the MAC addresses it was asked to broadcast.</summary>
  private sealed class WakeRecordingAgent : RefusingAgent
  {
    public List<string> Requested { get; } = [];

    public override Task<GatewayReply<bool>> SendWakePacket(IReadOnlyList<string> macAddresses, CancellationToken cancellationToken)
    {
      Requested.AddRange(macAddresses);
      return Task.FromResult(GatewayReply.Accept(true));
    }
  }

  /// <summary>Takes the wake call and never answers it until the test lets go, like a neighbor that has gone to sleep.</summary>
  private sealed class SilentWakeAgent : RefusingAgent
  {
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool WasCalled { get; private set; }

    public void Release() => _released.TrySetResult();

    public override async Task<GatewayReply<bool>> SendWakePacket(IReadOnlyList<string> macAddresses, CancellationToken cancellationToken)
    {
      WasCalled = true;
      await _released.Task;
      return GatewayReply.Refuse<bool>("Too late.");
    }
  }
}
