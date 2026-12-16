using StealthDesk.Contracts.Devices;
using StealthDesk.Core.Security;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>An agent reporting a failed self-update over the gateway, as its own signed message.</summary>
public class UpdateFailureGatewayTests
{
  [Fact]
  public async Task AnAgent_ReportsAFailedUpdate_AndItIsStored()
  {
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server);
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);

    var at = DateTimeOffset.UtcNow.AddMinutes(-5);
    var failure = new UpdateFailure { Version = "1.6.0", Reason = "The build wasn't signed by a trusted key.", At = at };
    var reply = await agent.Channel.Server.SubmitUpdateFailure(agent.Signer.Sign(new UpdateFailureReport(deviceId, failure), agent.Keys.PrivateKey));

    Assert.True(reply.Accepted, reply.Error);
    var stored = await server.WithDbAsync(db => db.Devices.SingleAsync());
    Assert.Equal("1.6.0", stored.FailedUpdateVersion);
    Assert.Equal("The build wasn't signed by a trusted key.", stored.FailedUpdateReason);
  }

  [Fact]
  public async Task AnUpdateFailure_SignedByAnotherKey_IsRefused()
  {
    using var server = await ServerHost.OnPostgresAsync();
    await using var agent = await TestAgent.ConnectAsync(server);
    var deviceId = Guid.NewGuid();
    Assert.True((await agent.ReportAsync(TestAgent.Report(deviceId))).Accepted);

    // A key the device never registered with: the server trusts only the one it saw.
    var impostor = new MessageSigner(TimeProvider.System).CreateKeys();
    var failure = new UpdateFailure { Version = "1.6.0", Reason = "spoofed", At = DateTimeOffset.UtcNow };
    var reply = await agent.Channel.Server.SubmitUpdateFailure(agent.Signer.Sign(new UpdateFailureReport(deviceId, failure), impostor.PrivateKey));

    Assert.False(reply.Accepted);
    Assert.Null(await server.WithDbAsync(db => db.Devices.Select(x => x.FailedUpdateVersion).SingleAsync()));
  }
}
