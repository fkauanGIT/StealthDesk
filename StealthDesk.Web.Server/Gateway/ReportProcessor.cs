using StealthDesk.Core.Security;
using StealthDesk.Web.Server.Dashboard;
using StealthDesk.Web.Server.Devices;
using StealthDesk.Web.Server.InstallerKeys;

namespace StealthDesk.Web.Server.Gateway;

/// <summary>
/// Decides whether a signed report is trusted and, if so, stores it. Kept apart from the hub so the rules
/// can be followed (and tested) without a SignalR connection.
/// </summary>
public sealed class ReportProcessor(
  IDeviceRegistry registry,
  IDeviceNotifier notifier,
  InstallerKeyService installerKeys,
  IMessageSigner signer,
  IOptionsSnapshot<GatewayOptions> options,
  TimeProvider clock,
  ILogger<ReportProcessor> logger)
{
  public async Task<GatewayReply<ReportReceipt>> ProcessAsync(
    SignedEnvelope<DeviceReport> envelope,
    ReportOrigin connection,
    CancellationToken cancellationToken = default)
  {
    // Read the payload from the bytes the signature covers, not the separately carried copy, so what we act on is
    // exactly what was signed. A known device is then found by the identity inside those bytes.
    if (!signer.TryReadSignedPayload(envelope, out var report))
    {
      logger.LogWarning("Refused a report on a signed payload that couldn't be read.");
      return GatewayReply.Refuse<ReportReceipt>("The report could not be read.");
    }

    var known = report.DeviceId == Guid.Empty
      ? null
      : await registry.FindAsync(report.DeviceId, cancellationToken);

    // A known device signing with the key it registered is trusted as it is; any installer key it sends is ignored.
    if (known is not null && signer.HasValidSignature(envelope, known.PublicKey))
    {
      if (!IsRecent(envelope))
      {
        return Refuse(report, "Timestamp expired.");
      }

      var tenant = report.TenantId == Guid.Empty ? known.TenantId : report.TenantId;
      return await SaveAsync(report with { TenantId = tenant }, connection, known.PublicKey, allowNew: false, cancellationToken);
    }

    // Anything else takes an installer key: a new device joining, or a reinstalled one bringing a new signing key.
    if (string.IsNullOrEmpty(report.InstallerKey))
    {
      return Refuse(report, known is null ? "Unknown device." : "Signature verification failed.");
    }

    if (!MessageSigner.IsWellFormedPublicKey(envelope.SignerKey))
    {
      return Refuse(report, "Invalid public key.");
    }

    if (!signer.HasValidSignature(envelope, envelope.SignerKey))
    {
      return Refuse(report, "Signature verification failed.");
    }

    if (!IsRecent(envelope))
    {
      return Refuse(report, "Timestamp expired.");
    }

    var key = await installerKeys.CheckAsync(report.InstallerKey, cancellationToken);
    if (key is null)
    {
      return Refuse(report, "Invalid installer key.");
    }

    if (known is not null)
    {
      if (known.TenantId != key.TenantId)
      {
        return Refuse(report, "The device belongs to another tenant.");
      }

      if (!await installerKeys.MayReinstallAsync(key, known, cancellationToken))
      {
        return Refuse(report, "The installer key's creator may not install an agent on this device.");
      }
    }

    // The device joins the key's tenant, whatever an agent remembered from a server it reported to before.
    var deviceId = report.DeviceId == Guid.Empty ? Guid.NewGuid() : report.DeviceId;
    var address = connection.RemoteAddress is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4() : connection.RemoteAddress;
    if (!await installerKeys.RedeemAsync(key.Id, deviceId, address?.ToString(), cancellationToken))
    {
      return Refuse(report, "Invalid installer key.");
    }

    logger.LogInformation("Device {DeviceId} ({MachineName}) used installer key {KeyId}.", deviceId, report.MachineName, key.Id);
    // A new device goes into the key's group; a reinstalled one keeps the groups it had.
    var placeIn = known is null ? key.DeviceGroupId : null;
    return await SaveAsync(report with { DeviceId = deviceId, TenantId = key.TenantId }, connection, envelope.SignerKey, allowNew: true, cancellationToken, placeIn, key.Id);
  }

  /// <summary>
  /// Verifies a signed update-failure message against the device's known key and stores it. A separate call from the
  /// heartbeat so the report's shape never changes; an unknown device or a bad signature is refused.
  /// </summary>
  public async Task<GatewayReply<bool>> ProcessUpdateFailureAsync(
    SignedEnvelope<UpdateFailureReport> envelope,
    CancellationToken cancellationToken = default)
  {
    if (!signer.TryReadSignedPayload(envelope, out var payload))
    {
      logger.LogWarning("Refused an update failure on a signed payload that couldn't be read.");
      return GatewayReply.Refuse<bool>("The update failure could not be read.");
    }

    var known = payload.DeviceId == Guid.Empty ? null : await registry.FindAsync(payload.DeviceId, cancellationToken);
    if (known is null || !signer.HasValidSignature(envelope, known.PublicKey))
    {
      logger.LogWarning(
        "Refused an update failure for device {DeviceId}: {Reason}.",
        payload.DeviceId,
        known is null ? "unknown device" : "signature verification failed");
      return GatewayReply.Refuse<bool>(known is null ? "Unknown device." : "Signature verification failed.");
    }

    if (options.Value.ClockTolerance is { } tolerance && !signer.IsRecent(envelope, tolerance))
    {
      return GatewayReply.Refuse<bool>("Timestamp expired.");
    }

    var device = await registry.SaveUpdateFailureAsync(payload.DeviceId, payload.Failure, cancellationToken);
    if (device is not null)
    {
      await notifier.DeviceChangedAsync(device);
    }

    return GatewayReply.Accept(true);
  }

  private bool IsRecent(SignedEnvelope<DeviceReport> envelope) =>
    options.Value.ClockTolerance is not { } tolerance || signer.IsRecent(envelope, tolerance);

  private async Task<GatewayReply<ReportReceipt>> SaveAsync(
    DeviceReport report,
    ReportOrigin connection,
    string publicKey,
    bool allowNew,
    CancellationToken cancellationToken,
    Guid? placeIn = null,
    Guid? installerKeyId = null)
  {
    var saved = await registry.SaveReportAsync(report, connection, publicKey, allowNew, cancellationToken);
    if (!saved.Succeeded)
    {
      return Refuse(report, saved.Error);
    }

    var device = saved.Value!;
    if (placeIn is { } group)
    {
      await installerKeys.PlaceAsync(device, group, installerKeyId, cancellationToken);
    }

    await notifier.DeviceChangedAsync(device);
    return GatewayReply.Accept(new ReportReceipt(device.Id, device.TenantId, clock.GetUtcNow()));
  }

  private GatewayReply<ReportReceipt> Refuse(DeviceReport report, string reason)
  {
    logger.LogWarning("Refused report from device {DeviceId} ({MachineName}): {Reason}", report.DeviceId, report.MachineName, reason);
    return GatewayReply.Refuse<ReportReceipt>(reason);
  }
}
