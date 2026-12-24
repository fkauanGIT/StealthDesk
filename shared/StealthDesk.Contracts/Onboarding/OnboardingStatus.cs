namespace StealthDesk.Contracts.Onboarding;

/// <summary>How far a tenant has come through the getting-started steps the devices page shows while it's empty.</summary>
public sealed record OnboardingStatus
{
  /// <summary>A device is connected, or an installer key is ready to bring the first one in.</summary>
  public bool HasDevice { get; init; }

  /// <summary>Someone else has been invited, or already shares the tenant.</summary>
  public bool HasTeam { get; init; }

  /// <summary>Access has been granted to at least one person or group.</summary>
  public bool HasPermissions { get; init; }

  /// <summary>How many of the three steps are done, for the "X of 3 steps done" line.</summary>
  public int DoneCount => (HasDevice ? 1 : 0) + (HasTeam ? 1 : 0) + (HasPermissions ? 1 : 0);
}
