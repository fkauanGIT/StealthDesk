using System.Runtime.CompilerServices;
using StealthDesk.Agent.Core.Files;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Contracts.Devices;

namespace StealthDesk.Agent.Core.LogFiles;

/// <summary>Lists and resolves the agent's own log files, all kept in one folder next to its settings.</summary>
public sealed class AgentLogFiles(IAgentPaths paths) : ILogFiles
{
  private const string DesktopClientPrefix = "desktop-client-session";

  public IReadOnlyList<LogFileGroup> List()
  {
    var directory = Directory();
    if (!System.IO.Directory.Exists(directory))
    {
      return [];
    }

    return new DirectoryInfo(directory).EnumerateFiles("*.log")
      .Select(file => (Source: Classify(file.Name), Entry: new LogFileEntry(file.Name, file.Length, file.LastWriteTimeUtc)))
      .GroupBy(x => x.Source, StringComparer.Ordinal)
      .Select(group => new LogFileGroup(group.Key, [.. group.Select(x => x.Entry).OrderByDescending(x => x.ModifiedAt)]))
      .OrderBy(group => group.Source, StringComparer.Ordinal)
      .ToList();
  }

  public PreparedDownload PrepareDownload(string fileName)
  {
    // A bare name already in the listing, nothing else: no directory separator, and no name invented by the caller.
    if (fileName.Contains(Path.DirectorySeparatorChar) || fileName.Contains(Path.AltDirectorySeparatorChar)
      || !List().Any(group => group.Files.Any(file => file.Name == fileName)))
    {
      return PreparedDownload.NotFound;
    }

    var path = Path.Combine(Directory(), fileName);
    if (!File.Exists(path))
    {
      return PreparedDownload.NotFound;
    }

    var file = new FileInfo(path);
    return new PreparedDownload(true, file.Name, file.Length, path, IsTemporary: false);
  }

  public async IAsyncEnumerable<byte[]> ReadFile(string path, [EnumeratorCancellation] CancellationToken cancellationToken)
  {
    // FileShare.ReadWrite: today's file is still open for the agent's own logger to append to, and a plainer
    // File.OpenRead (FileShare.Read only) collides with that and throws instead of just reading what's there.
    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    var buffer = new byte[ChunkSizeBytes];
    int read;
    while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
    {
      // A copy: the shared buffer would be overwritten by the next read before an earlier chunk finished sending.
      yield return buffer[..read];
    }
  }

  private const int ChunkSizeBytes = 64 * 1024;

  private string Directory() => Path.GetDirectoryName(paths.LogFile)!;

  private static string Classify(string fileName) =>
    fileName.StartsWith(DesktopClientPrefix, StringComparison.OrdinalIgnoreCase) ? "Desktop client" : "Agent";
}
