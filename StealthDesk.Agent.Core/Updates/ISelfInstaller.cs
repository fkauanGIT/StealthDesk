namespace StealthDesk.Agent.Core.Updates;

/// <summary>Installs a verified agent build on this platform, replacing the running agent.</summary>
public interface ISelfInstaller
{
  /// <summary>
  /// Extracts the zip into a folder only the system account can write and starts the update from it, which stops this
  /// agent and brings up the new one. The build at <paramref name="verifiedZipPath"/> has already been checked against
  /// the trusted keys, so this only installs it.
  /// </summary>
  Task InstallAsync(string verifiedZipPath, CancellationToken cancellationToken);
}
