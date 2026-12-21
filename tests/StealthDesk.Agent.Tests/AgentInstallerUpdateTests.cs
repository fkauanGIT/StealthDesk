using System.Runtime.Versioning;
using StealthDesk.Agent.Core.Heartbeat;
using StealthDesk.Agent.Windows.Service;

namespace StealthDesk.Agent.Tests;

/// <summary>
/// A reinstall or update that fails after the server has accepted the device must leave the agent that was installed
/// in place and running, never wipe it (#316). Drives <see cref="AgentInstaller.InstallAsync"/> with a fake service
/// manager and no real OS side effects.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AgentInstallerUpdateTests : IDisposable
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"sd-install-{Guid.NewGuid():N}")).FullName;

  public void Dispose() => Directory.Delete(_root, recursive: true);

  [Fact]
  public async Task AFailedUpdate_LeavesThePreviousAgentInPlaceAndRunning()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows install paths.");
    var installation = Installed(out var source);

    // A service is already installed; starting the new agent fails after the join, as a start timeout would.
    var services = new FakeServiceManager { Installed = true, FailStartOnCall = 1 };
    var installer = new TestableInstaller(installation, services);

    var exit = await installer.InstallAsync(Path.Combine(source, installation.ExecutableName), Join(installation), Cancel);

    Assert.Equal(1, exit);
    Assert.True(File.Exists(installation.ExecutablePath));
    Assert.Equal("previous agent", File.ReadAllText(installation.ExecutablePath)); // restored, not wiped or left as the new copy
    Assert.True(services.Running); // the previous service was started again
    Assert.False(Directory.Exists(installation.InstallFolder + ".old"));
    Assert.False(Directory.Exists(installation.InstallFolder + ".new"));
  }

  [Fact]
  public async Task AnUpdateThatSucceeds_SwapsInTheNewFiles_AndRemovesTheOldFolder()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows install paths.");
    var installation = Installed(out var source);

    var accepted = Path.Combine(installation.DataFolder, AcceptedSignal.FileName);
    var services = new FakeServiceManager { Installed = true, WriteAcceptedSignalTo = accepted };
    var installer = new TestableInstaller(installation, services);

    var exit = await installer.InstallAsync(Path.Combine(source, installation.ExecutableName), Join(installation), Cancel);

    Assert.Equal(0, exit);
    Assert.Equal("new agent", File.ReadAllText(installation.ExecutablePath));
    Assert.True(services.Running);
    Assert.False(Directory.Exists(installation.InstallFolder + ".old"));
    Assert.False(Directory.Exists(installation.InstallFolder + ".new"));
  }

  // An agent already installed and working, plus a source folder holding the new build to install.
  private AgentInstallation Installed(out string source)
  {
    var installation = new AgentInstallation(null, isDebugBuild: false, "StealthDesk.Agent.exe",
      programFiles: Path.Combine(_root, "pf"), dataRoot: Path.Combine(_root, "pd"));
    Directory.CreateDirectory(installation.InstallFolder);
    File.WriteAllText(installation.ExecutablePath, "previous agent");
    Directory.CreateDirectory(installation.DataFolder);

    source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
    File.WriteAllText(Path.Combine(source, installation.ExecutableName), "new agent");
    return installation;
  }

  // The server accepts the device and the agent writes its accepted signal, as a real join does.
  private static AgentInstaller.Join Join(AgentInstallation installation) => _ =>
  {
    File.WriteAllText(Path.Combine(installation.DataFolder, AcceptedSignal.FileName), "joined");
    return Task.FromResult<string?>(null);
  };

  private sealed class FakeServiceManager : IServiceManager
  {
    private int _startCalls;

    public bool Installed { get; set; }

    public bool Running { get; private set; }

    /// <summary>Throw on this Start call (1 = the first), to simulate a start that fails after the join; 0 never fails.</summary>
    public int FailStartOnCall { get; set; }

    /// <summary>When a Start succeeds, write this file, standing in for the service coming up and writing its accepted signal.</summary>
    public string? WriteAcceptedSignalTo { get; set; }

    public bool Exists(string serviceName) => Installed;

    public void CreateOrUpdate(AgentInstallation installation, string description) => Installed = true;

    public void Start(string serviceName)
    {
      if (++_startCalls == FailStartOnCall)
      {
        throw new InvalidOperationException("the new agent's service didn't start.");
      }

      Running = true;
      if (WriteAcceptedSignalTo is { } path)
      {
        File.WriteAllText(path, "up");
      }
    }

    public void Stop(string serviceName) => Running = false;

    public void Delete(string serviceName) => Installed = false;
  }

  private sealed class TestableInstaller(AgentInstallation installation, IServiceManager services)
    : AgentInstaller(installation, TextWriter.Null, services)
  {
    protected override bool Elevated() => true;

    protected override void ProtectDataFolder() { }

    protected override void WriteAppsEntry() { }

    protected override void DeleteAppsEntry() { }

    protected override void EnableSecureAttention() { }

    protected override void DisableSecureAttention() { }
  }
}
