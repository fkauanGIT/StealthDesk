using MessagePack;

namespace StealthDesk.Contracts.Devices;

/// <summary>
/// An agent telling the server its last self-update failed. Sent as its own signed message, apart from the heartbeat
/// report, so the report's shape never changes and older servers keep verifying it.
/// </summary>
/// <param name="DeviceId">The device the failure belongs to; the server checks the signature against its known key.</param>
/// <param name="Failure">The version that failed, why, and when.</param>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record UpdateFailureReport(Guid DeviceId, UpdateFailure Failure);
