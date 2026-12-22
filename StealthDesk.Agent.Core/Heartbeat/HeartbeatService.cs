using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StealthDesk.Agent.Core.Inventory;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Contracts.Realtime;
using StealthDesk.Core.Security;
using StealthDesk.Realtime;

namespace StealthDesk.Agent.Core.Heartbeat;

public sealed class HeartbeatOptions
{
  public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>Sends a signed report on demand.</summary>
public interface IHeartbeat
{
  Task SendNowAsync(CancellationToken cancellationToken = default);

  /// <summary>The server's first answer to a report: null once one is accepted, otherwise why it was refused.</summary>
  Task<string?> FirstAnswer { get; }
}

/// <summary>
/// Tells the server "this device is alive, and this is its state" on a fixed interval.
/// The first report also establishes the device's identity: the key pair is created once and kept, and the installer
/// key, when there is one, goes along until the server accepts a report.
/// </summary>
public sealed class HeartbeatService(
  IRealtimeChannel<IAgentGateway> channel,
  IDeviceInventory inventory,
  ISettingsStore settings,
  IMessageSigner signer,
  Updates.UpdateStateStore updateState,
  IOptions<HeartbeatOptions> options,
  TimeProvider clock,
  ILogger<HeartbeatService> logger) : BackgroundService, IHeartbeat
{
  // Connect, reconnect and the timer can all ask for a report at once; they go out one at a time.
  private readonly SemaphoreSlim _sending = new(1, 1);

  private readonly TaskCompletionSource<string?> _firstAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);

  // Once a report is accepted the device is known and signs with its own key: the installer key isn't needed again.
  private bool _accepted;

  public Task<string?> FirstAnswer => _firstAnswer.Task;

  public async Task SendNowAsync(CancellationToken cancellationToken = default)
  {
    await _sending.WaitAsync(cancellationToken);
    try
    {
      if (!channel.IsConnected)
      {
        logger.LogDebug("Not connected; skipping heartbeat.");
        return;
      }

      var identity = settings.Current;
      var captured = await inventory.CaptureAsync(cancellationToken);
      var report = captured with
      {
        DeviceId = identity.DeviceId,
        TenantId = identity.TenantId,
        InstallerKey = _accepted || string.IsNullOrWhiteSpace(identity.InstallerKey) ? null : identity.InstallerKey,
      };

      var privateKey = await EnsurePrivateKeyAsync(identity, cancellationToken);
      var reply = await channel.Server.SubmitReport(signer.Sign(report, privateKey));

      if (!reply.Accepted || reply.Value is not { } receipt)
      {
        logger.LogWarning("The server refused the heartbeat: {Reason}", reply.Error);
        _firstAnswer.TrySetResult(reply.Error ?? "The server refused the report.");
        return;
      }

      _accepted = true;

      if (receipt.DeviceId != identity.DeviceId || receipt.TenantId != identity.TenantId)
      {
        logger.LogInformation("Server registered this device as {DeviceId}; saving it.", receipt.DeviceId);
        // Saving the identity rewrites the whole section, so the server address in use is kept along with it.
        await settings.SaveIdentityAsync(receipt.DeviceId, receipt.TenantId, cancellationToken);
      }
      else if (identity.ServerUrl is { } serverUrl)
      {
        // The device kept its id, so its identity wasn't rewritten. Still remember the server it just joined, so a
        // reinstall that moved the agent to a new --server address sticks instead of the service going back to the
        // old one (the save is skipped when the address is already the saved one).
        await settings.SaveServerUrlAsync(serverUrl, cancellationToken);
      }

      _firstAnswer.TrySetResult(null);

      logger.LogDebug("Heartbeat accepted.");

      await ReportFailedUpdateAsync(receipt.DeviceId, captured.AgentVersion, privateKey);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      logger.LogError(ex, "Heartbeat failed.");
    }
    finally
    {
      _sending.Release();
    }
  }

  // The failure rides its own signed message, not the heartbeat report, so the report's shape never changes and older
  // servers keep verifying it. A server that doesn't know the call yet just rejects it; that's fine.
  private async Task ReportFailedUpdateAsync(Guid deviceId, string agentVersion, string privateKey)
  {
    if (FailedUpdateToReport(agentVersion) is not { } failure)
    {
      return;
    }

    try
    {
      var report = new Contracts.Devices.UpdateFailureReport(deviceId, failure);
      var reply = await channel.Server.SubmitUpdateFailure(signer.Sign(report, privateKey));
      if (!reply.Accepted)
      {
        logger.LogWarning("The server refused the update failure: {Reason}", reply.Error);
      }
    }
    catch (Exception ex)
    {
      logger.LogDebug(ex, "Could not report the failed update; the server may not accept it yet.");
    }
  }

  // Don't report a failure for a version the agent already runs: the update either succeeded or was overtaken.
  private Contracts.Devices.UpdateFailure? FailedUpdateToReport(string agentVersion) =>
    updateState.Read().Failure is { } failure
      && Contracts.Agents.AgentVersion.Normalize(failure.Version) > Contracts.Agents.AgentVersion.Normalize(agentVersion)
        ? failure
        : null;

  public override void Dispose()
  {
    _sending.Dispose();
    base.Dispose();
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    using var timer = new PeriodicTimer(options.Value.Interval, clock);
    try
    {
      while (await timer.WaitForNextTickAsync(stoppingToken))
      {
        await SendNowAsync(stoppingToken);
      }
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }
  }

  private async Task<string> EnsurePrivateKeyAsync(AgentSettings identity, CancellationToken cancellationToken)
  {
    if (!string.IsNullOrWhiteSpace(identity.PrivateKey))
    {
      return identity.PrivateKey;
    }

    logger.LogInformation("First run: creating this device's key pair.");
    var keys = signer.CreateKeys();
    await settings.SavePrivateKeyAsync(keys.PrivateKey, cancellationToken);
    return keys.PrivateKey;
  }
}
