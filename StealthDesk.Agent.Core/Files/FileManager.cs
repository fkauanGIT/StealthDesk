using System.Buffers;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using StealthDesk.Contracts.Devices;

namespace StealthDesk.Agent.Core.Files;

/// <summary>
/// What <see cref="IFileManager.PrepareDownload"/> resolved a path to send: a plain file as-is, or a folder zipped
/// first into a temporary file that <paramref name="SourcePath"/> names. <paramref name="IsTemporary"/> tells the
/// caller to delete <paramref name="SourcePath"/> once the bytes are sent; a plain file is never deleted.
/// </summary>
public sealed record PreparedDownload(bool Exists, string FileName, long SizeBytes, string SourcePath, bool IsTemporary)
{
  public static readonly PreparedDownload NotFound = new(false, string.Empty, 0, string.Empty, false);
}

/// <summary>
/// What <see cref="IFileManager.PrepareUpload"/> resolved an upload to: a path to write to, or a reason it can't
/// proceed (the destination folder doesn't exist, or the file is already there and overwriting wasn't allowed).
/// </summary>
public sealed record PreparedUpload(bool Accepted, string TargetPath, string? Error)
{
  public static PreparedUpload Refuse(string error) => new(false, string.Empty, error);

  public static PreparedUpload Accept(string targetPath) => new(true, targetPath, null);
}

/// <summary>What <see cref="IFileManager.CreateDirectory"/> did: the new directory's full path, or why it refused.</summary>
public sealed record CreateDirectoryResult(bool Accepted, string TargetPath, string? Error)
{
  public static CreateDirectoryResult Refuse(string error) => new(false, string.Empty, error);

  public static CreateDirectoryResult Accept(string targetPath) => new(true, targetPath, null);
}

/// <summary>What <see cref="IFileManager.DeleteEntry"/> did, or why it refused.</summary>
public sealed record DeleteResult(bool Accepted, string? Error)
{
  public static readonly DeleteResult Ok = new(true, null);

  public static DeleteResult Refuse(string error) => new(false, error);
}

public interface IFileManager
{
  /// <summary>A directory's immediate contents. The agent's own system drive when <paramref name="path"/> is empty.</summary>
  DirectoryListing ListDirectory(string path);

  /// <summary>
  /// Resolves <paramref name="path"/> for download: a file as-is, or a folder zipped into a temporary file first
  /// (built right away, so its real size is known before any byte is sent). Not found, or a folder that couldn't
  /// be zipped, answers <see cref="PreparedDownload.NotFound"/>.
  /// </summary>
  PreparedDownload PrepareDownload(string path);

  /// <summary>The file's bytes, read a chunk at a time rather than all into memory at once.</summary>
  IAsyncEnumerable<byte[]> ReadFile(string path, CancellationToken cancellationToken);

  /// <summary>
  /// Resolves where an upload named <paramref name="fileName"/> should land inside <paramref name="directoryPath"/>.
  /// Doesn't touch the disk: a plain existence check, same as every other guard in this class.
  /// </summary>
  PreparedUpload PrepareUpload(string directoryPath, string fileName, bool overwrite);

  /// <summary>
  /// Writes <paramref name="chunks"/> into a new file at <paramref name="path"/>. <paramref name="overwrite"/>
  /// replaces whatever is there once every byte has arrived, never before; without it, a file that appeared since
  /// <see cref="PrepareUpload"/> checked fails the write instead of being silently replaced. Either way, a failed
  /// or cancelled write leaves <paramref name="path"/> exactly as it was: nothing partial under its name.
  /// </summary>
  Task WriteFile(string path, IAsyncEnumerable<byte[]> chunks, bool overwrite, CancellationToken cancellationToken);

  /// <summary>Creates an empty directory named <paramref name="name"/> inside <paramref name="directoryPath"/>.</summary>
  CreateDirectoryResult CreateDirectory(string directoryPath, string name);

  /// <summary>Deletes whatever is at <paramref name="path"/>: a file, or a directory with all of its contents.</summary>
  DeleteResult DeleteEntry(string path);
}

/// <summary>
/// Reads the agent's own machine's filesystem directly, with whatever access the account running it already has:
/// no sandboxing of the path, the same as the terminal running whatever command it's given. The permission to use
/// the feature at all is the only gate.
/// </summary>
public sealed class FileManager(ILogger<FileManager> logger) : IFileManager
{
  public DirectoryListing ListDirectory(string path)
  {
    var target = string.IsNullOrWhiteSpace(path) ? DefaultRoot() : path;
    if (!Directory.Exists(target))
    {
      return new DirectoryListing(target, Exists: false, []);
    }

    try
    {
      var entries = new DirectoryInfo(target).EnumerateFileSystemInfos()
        .Select(entry => new FileSystemEntry(
          entry.Name,
          entry is DirectoryInfo,
          entry is FileInfo file ? file.Length : 0,
          entry.LastWriteTimeUtc))
        .OrderByDescending(entry => entry.IsDirectory)
        .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();
      return new DirectoryListing(target, Exists: true, entries);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      // Listed as missing rather than erroring the whole call: the viewer can't tell "denied" from "gone" anyway.
      logger.LogDebug(ex, "Couldn't list {Path}.", target);
      return new DirectoryListing(target, Exists: false, []);
    }
  }

  public PreparedDownload PrepareDownload(string path)
  {
    if (Directory.Exists(path))
    {
      return ZipDirectory(path);
    }

    if (!File.Exists(path))
    {
      return PreparedDownload.NotFound;
    }

    var file = new FileInfo(path);
    return new PreparedDownload(true, file.Name, file.Length, path, IsTemporary: false);
  }

  private PreparedDownload ZipDirectory(string directoryPath)
  {
    var zipPath = Path.Combine(Path.GetTempPath(), $"stealthdesk-download-{Guid.NewGuid()}.zip");
    try
    {
      using (var zipStream = File.Create(zipPath))
      using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
      {
        AddDirectoryToZip(archive, directoryPath, entryPrefix: string.Empty);
      }

      var zipName = $"{new DirectoryInfo(directoryPath).Name}.zip";
      var zipSize = new FileInfo(zipPath).Length;
      return new PreparedDownload(true, zipName, zipSize, zipPath, IsTemporary: true);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't zip {Path}.", directoryPath);
      TryDeleteTempZip(zipPath);
      return PreparedDownload.NotFound;
    }
  }

  private void AddDirectoryToZip(ZipArchive archive, string directoryPath, string entryPrefix)
  {
    foreach (var filePath in SafeEnumerate(() => Directory.EnumerateFiles(directoryPath), directoryPath))
    {
      if (IsReparsePoint(filePath))
      {
        continue; // a junction or symlink: don't follow it, and don't fail the whole zip over it
      }

      try
      {
        // Open the source first: if it can't be read, no empty entry is left in the archive for it.
        using var source = OpenSharedRead(filePath);
        var entry = archive.CreateEntry($"{entryPrefix}{Path.GetFileName(filePath)}", CompressionLevel.Fastest);
        using var target = entry.Open();
        source.CopyTo(target);
      }
      catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
      {
        // One unreadable file (locked, denied, vanished mid-zip) is skipped, not fatal to the whole download.
        logger.LogDebug(ex, "Skipped {Path} while zipping.", filePath);
      }
    }

    foreach (var subdirectoryPath in SafeEnumerate(() => Directory.EnumerateDirectories(directoryPath), directoryPath))
    {
      if (IsReparsePoint(subdirectoryPath))
      {
        continue;
      }

      AddDirectoryToZip(archive, subdirectoryPath, $"{entryPrefix}{Path.GetFileName(subdirectoryPath)}/");
    }
  }

  // Open for reading even when another program holds the file open for writing (a log being appended, a database),
  // or is deleting it: read what's there now instead of throwing a sharing violation. Same reason remote logs does it.
  private static FileStream OpenSharedRead(string path) =>
    new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

  private IEnumerable<string> SafeEnumerate(Func<IEnumerable<string>> enumerate, string directoryPath)
  {
    try
    {
      return [.. enumerate()]; // materialize inside the try: enumeration throws while iterating, not when called
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't list {Path} while zipping.", directoryPath);
      return [];
    }
  }

  private static bool IsReparsePoint(string path)
  {
    try
    {
      return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      return true; // can't even read its attributes: leave it out rather than risk a cycle or a throw
    }
  }

  private void TryDeleteTempZip(string zipPath)
  {
    try
    {
      File.Delete(zipPath);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't delete the temporary zip {Path}.", zipPath);
    }
  }

  public async IAsyncEnumerable<byte[]> ReadFile(string path, [EnumeratorCancellation] CancellationToken cancellationToken)
  {
    await using var stream = OpenSharedRead(path);
    var buffer = new byte[ChunkSizeBytes];
    int read;
    while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
    {
      // A copy: the shared buffer would be overwritten by the next read before an earlier chunk finished sending.
      yield return buffer[..read];
    }
  }

  // Characters Windows refuses in a name. Path separators are left out on purpose: a name may still carry them, as
  // PrepareUpload documents, so a write can land wherever the agent's account could reach anyway. A ':' is in,
  // though: it opens an alternate data stream, so the upload would "succeed" under a name nobody asked for.
  private static readonly SearchValues<char> InvalidNameChars = SearchValues.Create("<>:\"|?*");

  // Device names Windows reserves, with or without an extension (CON, CON.txt). Matched without case.
  private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
  {
    "CON", "PRN", "AUX", "NUL",
    "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
    "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
  };

  // Refuses a file or folder name Windows can't store faithfully, before anything is written. Enforced here whatever
  // OS the check runs on, since the agent writes to Windows.
  private static string? NameError(string name)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      return "The name is empty.";
    }

    if (name.AsSpan().ContainsAny(InvalidNameChars) || name.AsSpan().ContainsAnyInRange('\0', '\u001f'))
    {
      return "The name can't contain any of < > : \" | ? * or control characters.";
    }

    if (name.EndsWith(' ') || name.EndsWith('.'))
    {
      return "The name can't end with a space or a dot.";
    }

    if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(name)))
    {
      return "That name is reserved by Windows.";
    }

    return null;
  }

  public PreparedUpload PrepareUpload(string directoryPath, string fileName, bool overwrite)
  {
    if (NameError(fileName) is { } nameError)
    {
      return PreparedUpload.Refuse(nameError);
    }

    if (!Directory.Exists(directoryPath))
    {
      return PreparedUpload.Refuse("The destination folder doesn't exist.");
    }

    // The permission to write anywhere the agent's own account can is the only gate, same as reading: a fileName
    // that climbs out of directoryPath lands wherever that account could already reach some other way.
    var targetPath = Path.Combine(directoryPath, fileName);
    if (File.Exists(targetPath) && !overwrite)
    {
      return PreparedUpload.Refuse("A file with that name already exists.");
    }

    return PreparedUpload.Accept(targetPath);
  }

  public async Task WriteFile(string path, IAsyncEnumerable<byte[]> chunks, bool overwrite, CancellationToken cancellationToken)
  {
    // Staged beside the destination, under a name of its own, so nothing appears under the final name until every
    // byte is in. Beside it, not in the temp folder: Windows keeps a moved file's permissions, so the file has to be
    // created where it will live to get that folder's.
    var tempPath = Path.Combine(Path.GetDirectoryName(path)!, $".stealthdesk-upload-{Guid.NewGuid():N}.tmp");
    try
    {
      await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
      {
        await foreach (var chunk in chunks.WithCancellation(cancellationToken))
        {
          await stream.WriteAsync(chunk, cancellationToken);
        }
      }

      if (overwrite && File.Exists(path))
      {
        // Unlike a move, a replacement keeps the permissions the file had.
        File.Replace(tempPath, path, destinationBackupFileName: null);
      }
      else
      {
        File.Move(tempPath, path, overwrite);
      }
    }
    catch
    {
      TryDeleteTempUpload(tempPath);
      throw;
    }
  }

  private void TryDeleteTempUpload(string tempPath)
  {
    try
    {
      File.Delete(tempPath);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't delete the temporary upload {Path}.", tempPath);
    }
  }

  public CreateDirectoryResult CreateDirectory(string directoryPath, string name)
  {
    if (NameError(name) is { } nameError)
    {
      return CreateDirectoryResult.Refuse(nameError);
    }

    if (!Directory.Exists(directoryPath))
    {
      return CreateDirectoryResult.Refuse("The destination folder doesn't exist.");
    }

    var targetPath = Path.Combine(directoryPath, name);
    if (Directory.Exists(targetPath) || File.Exists(targetPath))
    {
      return CreateDirectoryResult.Refuse("Something with that name already exists.");
    }

    try
    {
      Directory.CreateDirectory(targetPath);
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't create directory {Path}.", targetPath);
      return CreateDirectoryResult.Refuse("The device couldn't create the folder.");
    }

    return CreateDirectoryResult.Accept(targetPath);
  }

  public DeleteResult DeleteEntry(string path)
  {
    try
    {
      if (Directory.Exists(path))
      {
        Directory.Delete(path, recursive: true);
        return DeleteResult.Ok;
      }

      if (File.Exists(path))
      {
        File.Delete(path);
        return DeleteResult.Ok;
      }
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
      logger.LogDebug(ex, "Couldn't delete {Path}.", path);
      return DeleteResult.Refuse("The device couldn't delete it.");
    }

    return DeleteResult.Refuse("Not found.");
  }

  private const int ChunkSizeBytes = 64 * 1024;

  private static string DefaultRoot() => Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
}
