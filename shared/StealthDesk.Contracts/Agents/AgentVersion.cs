namespace StealthDesk.Contracts.Agents;

/// <summary>
/// The one rule for comparing agent version strings, shared so the agent's decision to self-update, the server's
/// "outdated" badge, and its failed-update clearing all sort versions the same way. They compare in the same domain
/// (the running agent version, the version a failed update targeted, and the server's agent version), so they must
/// always agree.
/// </summary>
public static class AgentVersion
{
  /// <summary>
  /// A version with its build filled in and no revision, so <c>1.5</c> and <c>1.5.0.0</c> compare equal. A build or
  /// revision the string lacks counts as zero, and anything unparseable becomes the lowest version, so it never looks
  /// newer than a real one.
  /// </summary>
  public static Version Normalize(string? version) =>
    Version.TryParse(version, out var parsed)
      ? new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0))
      : new Version(0, 0, 0);
}
