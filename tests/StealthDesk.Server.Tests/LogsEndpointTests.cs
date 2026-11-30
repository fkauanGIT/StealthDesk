using System.Net;
using System.Net.Http.Json;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Contracts.Realtime;
using StealthDesk.Realtime;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>A device's own log files, listed and downloaded over HTTP: both refused without <c>device.logs.read</c>.</summary>
public class LogsEndpointTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task WithoutThePermission_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var deviceId = await ReportDeviceAsync(server);
    var client = await ClientForAsync(server, "nobody@example.com", (_, _) => Task.CompletedTask);

    var response = await client.GetAsync(Routes.DeviceLogs(deviceId), Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task AnUnknownDevice_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var client = await ClientForAsync(server, "tech@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogs(Guid.NewGuid()), Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task WithThePermission_TheAgentsListing_ComesBackAsJson()
  {
    var groups = new[] { new LogFileGroup("Agent", [new LogFileEntry("agent.log", 123, DateTimeOffset.UtcNow)]) };
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server, callbacks: new LogListingAgent(groups));
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech-list@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogs(deviceId), Cancel);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var body = await response.Content.ReadFromJsonAsync<LogFileGroup[]>(Cancel);
    Assert.Equivalent(groups, body);
  }

  [Fact]
  public async Task WithThePermission_WhenTheDeviceIsOffline_ListingIsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var deviceId = await ReportDeviceAsync(server); // reports once, then disconnects: offline afterwards
    var client = await ClientForAsync(server, "tech-list2@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogs(deviceId), Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task Download_WithoutThePermission_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var deviceId = await ReportDeviceAsync(server);
    var client = await ClientForAsync(server, "nobody2@example.com", (_, _) => Task.CompletedTask);

    var response = await client.GetAsync(Routes.DeviceLogDownload(deviceId, "agent.log"), Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task Download_AFileTheAgentDoesNotHave_IsNotFound()
  {
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server, callbacks: new LogDownloadAgent(content: null, "agent.log"));
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech-dl1@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogDownload(deviceId, "not-there.log"), Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task Download_WithThePermission_StreamsTheAgentsBytes_AsPlainText()
  {
    var content = "line one\nline two\n"u8.ToArray();
    using var server = await ServerHost.OnPostgresAsync();
    var callbacks = new LogDownloadAgent(content, "agent.log");
    await using var agent = await TestAgent.ConnectAsync(server, callbacks: callbacks);
    callbacks.Channel = agent.Channel;
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech-dl2@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogDownload(deviceId, "agent.log"), Cancel);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
    Assert.Contains("agent.log", response.Content.Headers.ContentDisposition?.ToString());
    Assert.Equal(content, await response.Content.ReadAsByteArrayAsync(Cancel));
  }

  [Fact]
  public async Task Download_WithThePermission_StreamsAnEmptyFile()
  {
    using var server = await ServerHost.OnPostgresAsync();
    var callbacks = new LogDownloadAgent([], "agent.log");
    await using var agent = await TestAgent.ConnectAsync(server, callbacks: callbacks);
    callbacks.Channel = agent.Channel;
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    var client = await ClientForAsync(server, "tech-dl3@example.com", (server, user) =>
      TestPermissions.AssignAsync(server, user, PermissionNames.DeviceLogsRead, PermissionScopeKind.Tenant, user.TenantId));

    var response = await client.GetAsync(Routes.DeviceLogDownload(deviceId, "agent.log"), Cancel);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancel));
  }

  private static async Task<Guid> ReportDeviceAsync(ServerHost server)
  {
    await using var agent = await TestAgent.ConnectAsync(server);
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);
    return deviceId;
  }

  private static async Task<HttpClient> ClientForAsync(ServerHost server, string email, Func<ServerHost, UserRecord, Task> grant)
  {
    await grant(server, await TestAccounts.CreateUserAsync(server, email));
    var client = TestAccounts.Client(server);
    client.DefaultRequestHeaders.Add("Cookie", await TestAccounts.SignInForCookieAsync(server, email));
    return client;
  }

  /// <summary>An agent that answers the one listing it was given.</summary>
  private sealed class LogListingAgent(LogFileGroup[] groups) : RefusingAgent
  {
    public override Task<GatewayReply<IReadOnlyList<LogFileGroup>>> ListLogFiles(CancellationToken cancellationToken) =>
      Task.FromResult(GatewayReply.Accept<IReadOnlyList<LogFileGroup>>(groups));
  }

  /// <summary>
  /// An agent that answers a log download with the given bytes under the given name, sent over its real channel;
  /// <paramref name="content"/> null answers "doesn't exist" and sends nothing.
  /// </summary>
  private sealed class LogDownloadAgent(byte[]? content, string fileName) : RefusingAgent
  {
    /// <summary>Set after the test agent connects: the callbacks exist before its channel does.</summary>
    public IRealtimeChannel<IAgentGateway>? Channel { get; set; }

    public override Task<GatewayReply<FileDownloadInfo>> StartLogFileDownload(Guid transferId, string requestedName, CancellationToken cancellationToken)
    {
      if (content is null || requestedName != fileName)
      {
        return Task.FromResult(GatewayReply.Accept(new FileDownloadInfo(Exists: false, string.Empty, 0)));
      }

      _ = Channel!.Server.SendFileChunks(transferId, Chunks());
      return Task.FromResult(GatewayReply.Accept(new FileDownloadInfo(Exists: true, fileName, content.Length)));
    }

    // Zero chunks for an empty file, the same as the real agent's file reader: nothing to yield at all, not one
    // chunk of zero bytes.
    private async IAsyncEnumerable<byte[]> Chunks()
    {
      if (content!.Length > 0)
      {
        yield return content;
      }

      await Task.Yield();
    }
  }
}
