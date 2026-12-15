using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using StealthDesk.Agent.Core;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Agent.Core.Updates;
using StealthDesk.Branding;

namespace StealthDesk.Agent.Windows.Service;

/// <summary>
/// Installs a verified build by extracting it inside the agent's data folder — which only SYSTEM and administrators can
/// write — and running <c>update</c> from the extracted agent, the same path a hand-run update takes. Extracting and
/// running from that protected folder means nothing can swap the files between the signature check and the run.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSelfInstaller(IAgentPaths paths, ILogger<WindowsSelfInstaller> logger) : ISelfInstaller
{
  public Task InstallAsync(string verifiedZipPath, CancellationToken cancellationToken)
  {
    var installation = new AgentInstallation(
      paths.InstanceName == AgentPaths.DefaultInstance ? null : paths.InstanceName,
      AgentBuild.IsDebug,
      $"{Brand.AgentName}.exe");

    var staged = Path.Combine(paths.InstanceFolder, "update", "staged");
    if (Directory.Exists(staged))
    {
      Directory.Delete(staged, recursive: true);
    }

    ZipFile.ExtractToDirectory(verifiedZipPath, staged);

    var executable = Path.Combine(staged, installation.ExecutableName);
    var start = new ProcessStartInfo(executable) { UseShellExecute = false };
    start.ArgumentList.Add("update");
    if (!installation.IsDefaultInstance)
    {
      start.ArgumentList.Add("--instance");
      start.ArgumentList.Add(installation.InstanceName);
    }

    logger.LogInformation("Starting the update from {Executable}.", executable);
    Process.Start(start);
    return Task.CompletedTask;
  }
}
