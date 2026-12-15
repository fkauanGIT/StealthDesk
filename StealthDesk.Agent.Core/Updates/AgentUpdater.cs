using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Agents;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>
/// Checks the server for a newer signed agent build and, when there is one, downloads it, verifies its signature, and
/// hands it to the platform installer. A build is installed only when its version is higher than this agent's and one
/// of the trusted keys signed exactly that zip as exactly that version, over HTTPS. After
/// <see cref="MaxAttempts"/> tries at the same version it stops until the server offers a different one.
/// </summary>
public sealed class AgentUpdater(
  HttpClient http,
  ISettingsStore settings,
  IAgentPaths paths,
  ISelfInstaller installer,
  InstalledAgentVersion installed,
  IReadOnlyList<string> trustedKeys,
  ILogger<AgentUpdater> logger)
{
  public const int MaxAttempts = 3;

  private string UpdateFolder => Path.Combine(paths.InstanceFolder, "update");
  private string AttemptsFile => Path.Combine(UpdateFolder, "attempts.json");

  public async Task CheckOnceAsync(CancellationToken cancellationToken)
  {
    var current = settings.Current;
    if (!current.AutomaticUpdates)
    {
      logger.LogDebug("Automatic updates are off (Agent:AutomaticUpdates); not checking.");
      return;
    }

    if (current.ServerUrl is not { } server)
    {
      return;
    }

    if (!server.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
      logger.LogWarning("The server address {Server} isn't HTTPS; not updating over it.", server);
      return;
    }

    logger.LogInformation("Checking {Server} for a newer agent build; this agent is {Installed}.", server, installed.Value);

    var signature = await GetSignatureAsync(server, cancellationToken);
    if (signature is null)
    {
      logger.LogDebug("The server has no signed build to offer.");
      return;
    }

    var offered = NormalizeVersion(signature.Version);
    if (offered <= installed.Value)
    {
      logger.LogDebug("The server's build {Offered} isn't newer; nothing to do.", offered);
      return;
    }

    var attempts = LoadAttempts();
    var soFar = string.Equals(attempts.Version, signature.Version, StringComparison.Ordinal) ? attempts.Count : 0;
    if (soFar >= MaxAttempts)
    {
      logger.LogWarning("Version {Version} failed {Count} times already; waiting for the server to offer another.", signature.Version, soFar);
      return;
    }

    logger.LogInformation("The server offers {Offered}; this agent is {Installed}. Updating.", offered, installed.Value);

    // Count the attempt before trying it, so a build that never installs — one that won't verify, or a download that
    // keeps failing — can't be retried forever.
    SaveAttempts(new UpdateAttempts(signature.Version, soFar + 1));

    Directory.CreateDirectory(UpdateFolder);
    var zipPath = Path.Combine(UpdateFolder, AgentDownloadCatalogFileName);
    if (!await DownloadAsync(server, zipPath, cancellationToken))
    {
      return;
    }

    await using (var zip = File.OpenRead(zipPath))
    {
      if (!ReleaseSignature.Verify(zip, signature, trustedKeys))
      {
        logger.LogError("The build the server offered as {Version} isn't signed by a trusted key; not installing it.", signature.Version);
        return;
      }
    }

    logger.LogInformation("Verified {Version}; installing.", signature.Version);
    await installer.InstallAsync(zipPath, cancellationToken);
  }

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

  private UpdateAttempts LoadAttempts()
  {
    try
    {
      return File.Exists(AttemptsFile)
        ? JsonSerializer.Deserialize<UpdateAttempts>(File.ReadAllText(AttemptsFile)) ?? UpdateAttempts.None
        : UpdateAttempts.None;
    }
    catch (Exception ex) when (ex is IOException or JsonException)
    {
      return UpdateAttempts.None;
    }
  }

  private void SaveAttempts(UpdateAttempts attempts)
  {
    try
    {
      Directory.CreateDirectory(UpdateFolder);
      File.WriteAllText(AttemptsFile, JsonSerializer.Serialize(attempts));
    }
    catch (IOException ex)
    {
      logger.LogWarning(ex, "Couldn't record the update attempt.");
    }
  }

  /// <summary>A version with its build filled in and no revision, so "1.5.0" and "1.5.0.0" compare equal.</summary>
  public static Version NormalizeVersion(string? version) =>
    Version.TryParse(version, out var parsed)
      ? new Version(parsed.Major, parsed.Minor, parsed.Build < 0 ? 0 : parsed.Build)
      : new Version(0, 0, 0);

  internal static readonly string AgentDownloadCatalogFileName = $"{StealthDesk.Branding.Brand.AgentName}.zip";

  /// <param name="Version">The version last attempted.</param>
  /// <param name="Count">How many times it has been attempted.</param>
  private sealed record UpdateAttempts(string? Version, int Count)
  {
    public static readonly UpdateAttempts None = new(null, 0);
  }
}
