using MessagePack;

namespace StealthDesk.Contracts.Devices;

/// <summary>
/// A failed attempt by an agent to update itself. The agent reports it with its heartbeat; the server shows it until
/// the device runs that version or a newer one.
/// </summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record UpdateFailure
{
  /// <summary>The version the agent tried to install.</summary>
  public string Version { get; init; } = string.Empty;

  /// <summary>Why the build didn't install.</summary>
  public string Reason { get; init; } = string.Empty;

  /// <summary>When the attempt failed.</summary>
  public DateTimeOffset At { get; init; }
}
