using System.Runtime.Versioning;
using StealthDesk.Agent.Windows.DesktopClients;
using StealthDesk.Ipc;

namespace StealthDesk.Agent.Tests;

/// <summary>
/// The agent serves the desktop client pipe. If another program claims the name first, the agent must refuse to serve
/// rather than run a second instance alongside it, where it could pose as the agent to desktop clients.
/// </summary>
[SupportedOSPlatform("windows6.1")]
public sealed class PipeSquatTests
{
  private readonly string _pipeName = $"StealthDesk-squat-test-{Guid.NewGuid():N}";

  [Fact]
  public void Create_RefusesToStart_WhenAnotherProgramAlreadyHoldsThePipe()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Named pipe servers behave this way on Windows.");

    // A program squats the name before the agent, without asking to be the first instance.
    using var squatter = Pipes.CreateServer(_pipeName);

    // Session id other than 0 keeps the default access, so the test needs no elevation. Windows denies a
    // second claim of a name already taken with the first-instance flag.
    var server = new WindowsDesktopClientPipeServer(_pipeName, sessionId: 1);
    Assert.Throws<UnauthorizedAccessException>(server.Create);
  }

  [Fact]
  public void Create_StillServesFurtherClients_OnceTheAgentOwnsThePipe()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Named pipe servers behave this way on Windows.");

    var server = new WindowsDesktopClientPipeServer(_pipeName, sessionId: 1);

    // The first instance claims the name; a second may still be served while the first is connected.
    using var first = server.Create();
    using var second = server.Create();

    Assert.NotNull(second);
  }
}
