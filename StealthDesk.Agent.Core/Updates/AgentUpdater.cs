using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Agents;
using StealthDesk.Contracts.Devices;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>
/// Checks the server for a newer signed agent build and, when there is one, downloads it, verifies its signature, and
/// hands it to the platform installer. A build is installed only when its version is higher than this agent's and one
/// of the trusted keys signed exactly that zip as exactly that version, over HTTPS. After <see cref="MaxAttempts"/>
/// tries at the same version it stops until the server offers a different one, or until the server asks it to retry.
/// Each failed attempt is recorded so the heartbeat can report it.
/// </summary>
public sealed class AgentUpdater(
  HttpClient http,
  ISettingsStore settings,
  IAgentPaths paths,
  ISelfInstaller installer,
  UpdateStateStore state,
  InstalledAgentVersion installed,
  IReadOnlyList<string> trustedKeys,
  TimeProvider clock,
  ILogger<AgentUpdater> logger) : ISelfUpdater
{
  public const int MaxAttempts = 3;

  public Task<bool> RetryNowAsync(CancellationToken cancellationToken) => CheckOnceAsync(cancellationToken, force: true);

  /// <param name="force">Attempt even if this version already reached the limit, as when the server asks for a retry.</param>
  /// <returns>True when an update was started (this agent is being replaced).</returns>
  public async Task<bool> CheckOnceAsync(CancellationToken cancellationToken, bool force = false)
  {
    var current = settings.Current;
    if (!current.AutomaticUpdates && !force)
    {
      logger.LogDebug("Automatic updates are off (Agent:AutomaticUpdates); not checking.");
      return false;
    }

    if (current.ServerUrl is not { } server)
    {
      return false;
    }

    if (!server.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
      logger.LogWarning("The server address {Server} isn't HTTPS; not updating over it.", server);
      return false;
    }

    logger.LogInformation("Checking {Server} for a newer agent build; this agent is {Installed}.", server, installed.Value);

    var signature = await GetSignatureAsync(server, cancellationToken);
    if (signature is null)
    {
      logger.LogDebug("The server has no signed build to offer.");
      return false;
    }

    var offered = NormalizeVersion(signature.Version);
    if (offered <= installed.Value)
    {
      logger.LogDebug("The server's build {Offered} isn't newer; nothing to do.", offered);
      return false;
    }

    var attempts = state.Read();
    var soFar = string.Equals(attempts.AttemptVersion, signature.Version, StringComparison.Ordinal) ? attempts.AttemptCount : 0;
    if (!force && soFar >= MaxAttempts)
    {
      // A build that got this far every time without the agent coming back up (an install the server rejected) leaves
      // no download or verify failure to report, so make sure the exhausted version is recorded anyway.
      if (attempts.Failure is null || !string.Equals(attempts.Failure.Version, signature.Version, StringComparison.Ordinal))
      {
        state.Write(attempts with { Failure = Failure(signature.Version, $"The update didn't complete after {MaxAttempts} attempts.") });
      }

      logger.LogWarning("Version {Version} failed {Count} times already; waiting for the server to offer another.", signature.Version, soFar);
      return false;
    }

    logger.LogInformation("The server offers {Offered}; this agent is {Installed}. Updating.", offered, installed.Value);

    var folder = Path.Combine(paths.InstanceFolder, "update");
    Directory.CreateDirectory(folder);
    var zipPath = Path.Combine(folder, AgentZipFileName);
    if (!await DownloadAsync(server, zipPath, cancellationToken))
    {
      // A download that never arrives (a server briefly unreachable) is transient and records a failure to report,
      // but does not count as an attempt: a flaky network alone must not strand the agent on an old version.
      RecordFailure(signature.Version, "The build couldn't be downloaded from the server.");
      return false;
    }

    // Count the attempt now the build is in hand, so a build that verifies and installs yet never comes back up
    // (or one that keeps failing verification) can't be retried without end, while transient download failures don't.
    state.Write(attempts with { AttemptVersion = signature.Version, AttemptCount = soFar + 1 });

    await using (var zip = File.OpenRead(zipPath))
    {
      if (!ReleaseSignature.Verify(zip, signature, trustedKeys))
      {
        logger.LogError("The build the server offered as {Version} isn't signed by a trusted key; not installing it.", signature.Version);
        RecordFailure(signature.Version, "The build wasn't signed by a trusted key.");
        return false;
      }
    }

    logger.LogInformation("Verified {Version}; installing.", signature.Version);
    await installer.InstallAsync(zipPath, cancellationToken);
    return true;
  }

  private void RecordFailure(string version, string reason) =>
    state.Write(state.Read() with { Failure = Failure(version, reason) });

  private UpdateFailure Failure(string version, string reason) =>
    new() { Version = version, Reason = reason, At = clock.GetUtcNow() };

  private async Task<AgentSignature?> GetSignatureAsync(Uri server, CancellationToken cancellationToken)
  {
    try
    {
      using var response = await http.GetAsync(new Uri(server, Routes.WindowsAgentSignature), cancellationToken);
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        // A server built from source has no signed build to hand out.
        return null;
      }

      response.EnsureSuccessStatusCode();
      return await response.Content.ReadFromJsonAsync<AgentSignature>(cancellationToken);
    }
    catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
    {
      logger.LogWarning(ex, "Couldn't read the server's agent signature.");
      return null;
    }
  }

  private async Task<bool> DownloadAsync(Uri server, string zipPath, CancellationToken cancellationToken)
  {
    try
    {
      using var response = await http.GetAsync(new Uri(server, Routes.WindowsAgentDownload), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
      response.EnsureSuccessStatusCode();
      await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
      await using var file = File.Create(zipPath);
      await source.CopyToAsync(file, cancellationToken);
      return true;
    }
    catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
    {
      logger.LogWarning(ex, "Couldn't download the agent build from the server.");
      return false;
    }
  }

  /// <summary>A version with its build filled in and no revision, so "1.5.0" and "1.5.0.0" compare equal.</summary>
  public static Version NormalizeVersion(string? version) =>
    Version.TryParse(version, out var parsed)
      ? new Version(parsed.Major, parsed.Minor, parsed.Build < 0 ? 0 : parsed.Build)
      : new Version(0, 0, 0);

  internal static readonly string AgentZipFileName = $"{StealthDesk.Branding.Brand.AgentName}.zip";
}
