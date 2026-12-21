using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Agent.Core.Updates;
using StealthDesk.Agent.Tests.Fakes;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Agents;

namespace StealthDesk.Agent.Tests;

/// <summary>The agent deciding whether to update itself from its server, and only installing a verified, newer build.</summary>
public sealed class AgentUpdaterTests : IDisposable
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  private static readonly byte[] Build = [1, 2, 3, 4, 5];
  private static readonly Uri Server = new("https://server.test");

  private readonly TempAgentFolder _folder = new();

  public void Dispose() => _folder.Dispose();

  [Fact]
  public async Task UpdatesToANewerSignedBuild()
  {
    var (signature, trusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);
    var installer = new RecordingInstaller();

    await Updater(server, installer, trusted, installed: "1.5.0").CheckOnceAsync(Cancel);

    Assert.Equal(Build, Assert.Single(installer.Installed));
  }

  [Fact]
  public async Task DoesNotInstallABuildThatDoesntVerify()
  {
    // Signed, but by a key the agent doesn't trust: the server could be lying about the build.
    var (signature, _) = Sign(Build, "1.6.0");
    var (_, otherTrusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);
    var installer = new RecordingInstaller();

    await Updater(server, installer, otherTrusted, installed: "1.5.0").CheckOnceAsync(Cancel);

    Assert.Empty(installer.Installed);
    Assert.Equal(1, server.DownloadRequests);
  }

  [Fact]
  public async Task DownloadsNothingWhenUpdatesAreOff()
  {
    var (signature, trusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);
    var installer = new RecordingInstaller();

    await Updater(server, installer, trusted, installed: "1.5.0", automaticUpdates: false).CheckOnceAsync(Cancel);

    Assert.Empty(installer.Installed);
    Assert.Equal(0, server.SignatureRequests);
    Assert.Equal(0, server.DownloadRequests);
  }

  [Theory]
  [InlineData("1.5.0")] // The same version.
  [InlineData("1.4.0")] // An older one.
  public async Task DoesNotInstallABuildThatIsNotNewer(string offered)
  {
    var (signature, trusted) = Sign(Build, offered);
    var server = new FakeServer(Build, signature);
    var installer = new RecordingInstaller();

    await Updater(server, installer, trusted, installed: "1.5.0").CheckOnceAsync(Cancel);

    Assert.Empty(installer.Installed);
    Assert.Equal(0, server.DownloadRequests);
  }

  [Fact]
  public async Task StopsAfterThreeAttemptsAtTheSameVersion()
  {
    // A build that never verifies, so every attempt fails and the agent keeps seeing the same offer.
    var (signature, _) = Sign(Build, "1.6.0");
    var (_, otherTrusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);
    var installer = new RecordingInstaller();
    var updater = Updater(server, installer, otherTrusted, installed: "1.5.0");

    for (var i = 0; i < 5; i++)
    {
      await updater.CheckOnceAsync(Cancel);
    }

    Assert.Empty(installer.Installed);
    Assert.Equal(AgentUpdater.MaxAttempts, server.DownloadRequests);
  }

  [Fact]
  public async Task ATransientDownloadFailure_DoesNotConsumeAnAttempt()
  {
    // The build is good, but the download fails transiently more times than MaxAttempts (a server briefly
    // unreachable). A flaky network alone must not strand the agent: once a download succeeds, it still installs.
    var (signature, trusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature) { FailDownloads = AgentUpdater.MaxAttempts + 1 };
    var installer = new RecordingInstaller();
    var updater = Updater(server, installer, trusted, installed: "1.5.0");

    for (var i = 0; i < AgentUpdater.MaxAttempts + 2; i++)
    {
      await updater.CheckOnceAsync(Cancel);
    }

    Assert.Equal(Build, Assert.Single(installer.Installed));
  }

  [Fact]
  public async Task TriesAgainWhenTheServerOffersADifferentVersion()
  {
    var (failing, _) = Sign(Build, "1.6.0");
    var (_, otherTrusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, failing);
    var installer = new RecordingInstaller();
    var updater = Updater(server, installer, otherTrusted, installed: "1.5.0");

    // Burn the three attempts at 1.6.0.
    for (var i = 0; i < AgentUpdater.MaxAttempts; i++)
    {
      await updater.CheckOnceAsync(Cancel);
    }

    var next = Sign(Build, "1.7.0");
    server.Offer(next.Signature);
    await updater.CheckOnceAsync(Cancel);

    // The count reset, so 1.7.0 was downloaded even though 1.6.0 had stopped.
    Assert.Equal(AgentUpdater.MaxAttempts + 1, server.DownloadRequests);
  }

  [Fact]
  public async Task RecordsTheFailureSoItCanBeReported()
  {
    // Signed by a key the agent doesn't trust: the attempt fails at verification.
    var (signature, _) = Sign(Build, "1.6.0");
    var (_, otherTrusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);

    await Updater(server, new RecordingInstaller(), otherTrusted, installed: "1.5.0").CheckOnceAsync(Cancel);

    var failure = new UpdateStateStore(_folder.Paths).Read().Failure;
    Assert.NotNull(failure);
    Assert.Equal("1.6.0", failure.Version);
    Assert.NotEmpty(failure.Reason);
  }

  [Fact]
  public async Task ARetryTriesAgainEvenAfterTheLimit()
  {
    // A build that never verifies, so the three scheduled attempts all fail and the agent gives up on 1.6.0.
    var (signature, _) = Sign(Build, "1.6.0");
    var (_, otherTrusted) = Sign(Build, "1.6.0");
    var server = new FakeServer(Build, signature);
    var updater = Updater(server, new RecordingInstaller(), otherTrusted, installed: "1.5.0");

    for (var i = 0; i < AgentUpdater.MaxAttempts + 2; i++)
    {
      await updater.CheckOnceAsync(Cancel);
    }

    Assert.Equal(AgentUpdater.MaxAttempts, server.DownloadRequests);

    // The server asks it to try again: it attempts once more past the limit.
    await updater.RetryNowAsync(Cancel);

    Assert.Equal(AgentUpdater.MaxAttempts + 1, server.DownloadRequests);
  }

  private AgentUpdater Updater(FakeServer server, ISelfInstaller installer, IReadOnlyList<string> trusted, string installed, bool automaticUpdates = true)
  {
    var settings = new SettingsStore(Options.Create(new AgentSettings { ServerUrl = Server, AutomaticUpdates = automaticUpdates }), _folder.Paths);
    return new AgentUpdater(
      new HttpClient(server),
      settings,
      _folder.Paths,
      installer,
      new UpdateStateStore(_folder.Paths),
      new InstalledAgentVersion(AgentUpdater.NormalizeVersion(installed)),
      trusted,
      TimeProvider.System,
      NullLogger<AgentUpdater>.Instance);
  }

  private static (AgentSignature Signature, IReadOnlyList<string> Trusted) Sign(byte[] zip, string version)
  {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var signature = ReleaseSignature.Sign(new MemoryStream(zip), version, key);
    return (signature, [key.ExportSubjectPublicKeyInfoPem()]);
  }

  private sealed class RecordingInstaller : ISelfInstaller
  {
    public List<byte[]> Installed { get; } = [];

    public Task InstallAsync(string verifiedZipPath, CancellationToken cancellationToken)
    {
      Installed.Add(File.ReadAllBytes(verifiedZipPath));
      return Task.CompletedTask;
    }
  }

  private sealed class FakeServer(byte[] zip, AgentSignature? signature) : HttpMessageHandler
  {
    private AgentSignature? _signature = signature;

    public int SignatureRequests { get; private set; }
    public int DownloadRequests { get; private set; }

    /// <summary>Make this many download requests fail transiently, as a briefly unreachable server would, before any succeeds.</summary>
    public int FailDownloads { get; set; }

    public void Offer(AgentSignature next) => _signature = next;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      var path = request.RequestUri!.AbsolutePath;
      if (path == Routes.WindowsAgentSignature)
      {
        SignatureRequests++;
        return _signature is null
          ? new HttpResponseMessage(HttpStatusCode.NotFound)
          : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(_signature) };
      }

      if (path == Routes.WindowsAgentDownload)
      {
        if (FailDownloads > 0)
        {
          FailDownloads--;
          throw new HttpRequestException("The server is unreachable.");
        }

        DownloadRequests++;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) };
      }

      return await Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
  }
}
