using StealthDesk.Agent.Core.Files;
using StealthDesk.Contracts.Devices;

namespace StealthDesk.Agent.Core.LogFiles;

/// <summary>The agent's own log files: its own, and any desktop client session that ran on this device.</summary>
public interface ILogFiles
{
  IReadOnlyList<LogFileGroup> List();

  /// <summary>
  /// Resolves <paramref name="fileName"/> for download, only when it is exactly one of the names <see cref="List"/>
  /// gives: nothing outside the log folder, and nothing by a path instead of a bare name, is ever accepted.
  /// </summary>
  PreparedDownload PrepareDownload(string fileName);

  /// <summary>
  /// The file's bytes, read a chunk at a time. Shares the file for both reading and writing: today's is still open
  /// for the agent's own logger to append to, which a plainer read (as <see cref="Files.IFileManager.ReadFile"/>
  /// opens with) would collide with.
  /// </summary>
  IAsyncEnumerable<byte[]> ReadFile(string path, CancellationToken cancellationToken);
}
