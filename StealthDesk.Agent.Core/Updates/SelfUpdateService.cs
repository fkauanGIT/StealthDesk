using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>Checks for a newer agent build on start and every <see cref="CheckEvery"/> after that.</summary>
public sealed class SelfUpdateService(AgentUpdater updater, TimeProvider clock, ILogger<SelfUpdateService> logger) : BackgroundService
{
  public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);
  private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(15);

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    await CheckAsync(stoppingToken);

    using var timer = new PeriodicTimer(CheckEvery, clock);
    while (await timer.WaitForNextTickAsync(stoppingToken))
    {
      await CheckAsync(stoppingToken);
    }
  }

  private async Task CheckAsync(CancellationToken stoppingToken)
  {
    using var timeout = new CancellationTokenSource(CheckTimeout, clock);
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
    try
    {
      await updater.CheckOnceAsync(linked.Token);
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
      // Stopping.
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "The update check didn't finish.");
    }
  }
}
