using System.Reflection;
using StealthDesk.Contracts.Agents;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>The version of the running agent, used to tell whether the server has a newer build.</summary>
public sealed class InstalledAgentVersion(Version value)
{
  public Version Value { get; } = value;

  /// <summary>Read from the entry assembly's informational version, the same string releases are tagged with.</summary>
  public static InstalledAgentVersion Current { get; } = new(ReadOwnVersion());

  private static Version ReadOwnVersion()
  {
    var informational = Assembly.GetEntryAssembly()?
      .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
      .InformationalVersion.Split('+')[0];
    return AgentVersion.Normalize(informational);
  }
}
