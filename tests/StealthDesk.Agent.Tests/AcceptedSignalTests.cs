using Microsoft.Extensions.Logging.Abstractions;
using StealthDesk.Agent.Core.Heartbeat;
using StealthDesk.Agent.Core.Settings;

namespace StealthDesk.Agent.Tests;

public sealed class AcceptedSignalTests : IDisposable
{
  private readonly string _root = Directory.CreateTempSubdirectory().FullName;

  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  public void Dispose() => Directory.Delete(_root, recursive: true);

  [Fact]
  public async Task OnceTheServerAccepts_TheFileAppears() => Assert.True(File.Exists(await RunAsync(refusal: null)));

  [Fact]
  public async Task ARefusal_LeavesNoFile() => Assert.False(File.Exists(await RunAsync("The key was used up.")));

  private async Task<string> RunAsync(string? refusal)
  {
    var paths = new AgentPaths(null, isDebugBuild: false, _root);
    using var signal = new AcceptedSignal(new Answered(refusal), paths, NullLogger<AcceptedSignal>.Instance);

    await signal.StartAsync(Cancel);
    await signal.ExecuteTask!;

    return Path.Combine(paths.InstanceFolder, AcceptedSignal.FileName);
  }

  private sealed class Answered(string? refusal) : IHeartbeat
  {
    public Task<string?> FirstAnswer { get; } = Task.FromResult(refusal);

    public Task SendNowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
  }
}
