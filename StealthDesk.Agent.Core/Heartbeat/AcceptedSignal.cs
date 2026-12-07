using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StealthDesk.Agent.Core.Settings;

namespace StealthDesk.Agent.Core.Heartbeat;

/// <summary>
/// Leaves a file in the instance's folder once the server accepted this run. An update waits for it before throwing
/// away the agent it replaced.
/// </summary>
public sealed class AcceptedSignal(IHeartbeat heartbeat, IAgentPaths paths, ILogger<AcceptedSignal> logger) : BackgroundService
{
  public const string FileName = "accepted-by-server";

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    try
    {
      if (await heartbeat.FirstAnswer.WaitAsync(stoppingToken) is null)
      {
        Directory.CreateDirectory(paths.InstanceFolder);
        await File.WriteAllTextAsync(Path.Combine(paths.InstanceFolder, FileName), string.Empty, stoppingToken);
      }
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      logger.LogWarning(ex, "Couldn't record that the server accepted this agent.");
    }
  }
}
