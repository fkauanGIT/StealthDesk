using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using StealthDesk.Agent.Core.Files;

namespace StealthDesk.Agent.Tests;

/// <summary>
/// Reads and writes the agent's own machine's filesystem directly: no fake takes its place here, unlike every
/// other test that reaches <see cref="FileManager"/> only through a hand-written stand-in.
/// </summary>
public class FileManagerTests : IDisposable
{
  private readonly string _root = Path.Combine(Path.GetTempPath(), $"sd-filemanager-{Guid.NewGuid():N}");
  private readonly FileManager _files = new(NullLogger<FileManager>.Instance);
  private CancellationToken Cancel => TestContext.Current.CancellationToken;

  public FileManagerTests() => Directory.CreateDirectory(_root);

  [Fact]
  public async Task WriteFile_CreatesTheFile_WithEveryChunkInOrder()
  {
    var path = Path.Combine(_root, "new.bin");

    await _files.WriteFile(path, Chunks([1, 2, 3], [4, 5]), overwrite: false, Cancel);

    Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, await File.ReadAllBytesAsync(path, Cancel));
  }

  [Fact]
  public async Task WriteFile_LeavesNoFileBehind_WhenTheChunkStreamFails()
  {
    var path = Path.Combine(_root, "broken.bin");

    await Assert.ThrowsAsync<IOException>(() => _files.WriteFile(path, FailingChunks(), overwrite: false, Cancel));

    Assert.False(File.Exists(path));
    Assert.Empty(Directory.GetFiles(_root)); // no leftover temporary file either
  }

  [Fact]
  public async Task WriteFile_LeavesTheOriginalUntouched_WhenOverwriting_AndTheChunkStreamFails()
  {
    var path = Path.Combine(_root, "existing.bin");
    await File.WriteAllBytesAsync(path, [9, 9, 9], Cancel);

    await Assert.ThrowsAsync<IOException>(() => _files.WriteFile(path, FailingChunks(), overwrite: true, Cancel));

    Assert.Equal(new byte[] { 9, 9, 9 }, await File.ReadAllBytesAsync(path, Cancel));
    Assert.Single(Directory.GetFiles(_root)); // just the original; no leftover temporary file
  }

  [Fact]
  public async Task WriteFile_Replaces_WhenOverwriteIsTrue()
  {
    var path = Path.Combine(_root, "existing.bin");
    await File.WriteAllBytesAsync(path, [9, 9, 9], Cancel);

    await _files.WriteFile(path, Chunks([1, 2]), overwrite: true, Cancel);

    Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(path, Cancel));
  }

  [Fact]
  public async Task WriteFile_Refuses_WhenOverwriteIsFalse_AndAFileAppearedWhileItWasStillWriting()
  {
    var path = Path.Combine(_root, "race.bin");

    async IAsyncEnumerable<byte[]> ChunksThatCreateACollision()
    {
      yield return [1, 2, 3];
      // The exact race #303 describes: nothing was here when the caller checked (PrepareUpload), but something
      // else wrote this file while the upload was still streaming in.
      await File.WriteAllBytesAsync(path, [9, 9, 9], Cancel);
      yield return [4, 5];
    }

    await Assert.ThrowsAsync<IOException>(() => _files.WriteFile(path, ChunksThatCreateACollision(), overwrite: false, Cancel));

    Assert.Equal(new byte[] { 9, 9, 9 }, await File.ReadAllBytesAsync(path, Cancel));
    Assert.Single(Directory.GetFiles(_root)); // the file that appeared; no leftover temporary file
  }

  [Theory]
  [InlineData("a?b.txt")]       // '?' is invalid on Windows; comes from a macOS or Linux browser
  [InlineData("notes 10:30.txt")] // ':' would open an alternate data stream, writing to "notes 10" instead
  [InlineData("a|b.txt")]
  [InlineData("CON")]            // a reserved device name
  [InlineData("con.txt")]        // reserved even with an extension, and without regard to case
  [InlineData("trailing ")]      // a trailing space Windows would silently drop
  [InlineData("trailing.")]      // a trailing dot Windows would silently drop
  public void PrepareUpload_RefusesANameWindowsCantStore_WithAMessage(string fileName)
  {
    var prepared = _files.PrepareUpload(_root, fileName, overwrite: false);

    Assert.False(prepared.Accepted);
    Assert.False(string.IsNullOrWhiteSpace(prepared.Error));
  }

  [Fact]
  public void PrepareUpload_AcceptsAnOrdinaryName()
  {
    var prepared = _files.PrepareUpload(_root, "report 2026.txt", overwrite: false);

    Assert.True(prepared.Accepted);
    Assert.Equal(Path.Combine(_root, "report 2026.txt"), prepared.TargetPath);
  }

  // The exact validation message proves the name was refused up front, not by the OS failing to create it (which
  // gives a vague "couldn't create the folder" and, for a reserved name like NUL, may not fail at all).
  [Theory]
  [InlineData("bad?name", "The name can't contain any of < > : \" | ? * or control characters.")]
  [InlineData("NUL", "That name is reserved by Windows.")]
  public void CreateDirectory_RefusesANameWindowsCantStore_UpFront_WithAClearMessage(string name, string expectedError)
  {
    var result = _files.CreateDirectory(_root, name);

    Assert.False(result.Accepted);
    Assert.Equal(expectedError, result.Error);
    Assert.Empty(Directory.GetDirectories(_root));
  }

  [Fact]
  public async Task ReadFile_ReadsAFileAnotherProcessHasOpenForWriting()
  {
    var path = Path.Combine(_root, "busy.log");
    // Another program holds a write handle and shares only reading, the way a logger keeps today's file open.
    await using var writer = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    await writer.WriteAsync(new byte[] { 1, 2, 3 }, Cancel);
    await writer.FlushAsync(Cancel);

    var bytes = await Collect(_files.ReadFile(path, Cancel));

    Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
  }

  [Fact]
  public async Task ZipDirectory_SkipsAFileItCannotRead_AndStillZipsTheRest()
  {
    await File.WriteAllTextAsync(Path.Combine(_root, "good.txt"), "hello", Cancel);
    var locked = Path.Combine(_root, "locked.bin");
    await File.WriteAllBytesAsync(locked, [9], Cancel);
    // Held with no sharing at all, so even a shared-read open can't touch it.
    await using var exclusive = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    var names = EntryNames(await Collect(_files.ZipDirectory(_root, Cancel)));

    Assert.Contains("good.txt", names);
    Assert.DoesNotContain("locked.bin", names);
  }

  [Fact]
  public void PrepareDownload_OnAFolder_AnswersWithoutBuildingAZip()
  {
    File.WriteAllText(Path.Combine(_root, "a.txt"), "one");
    File.WriteAllText(Path.Combine(_root, "b.txt"), "two");

    var prepared = _files.PrepareDownload(_root);

    Assert.True(prepared.Exists);
    Assert.True(prepared.IsDirectory);
    Assert.Null(prepared.SizeBytes); // not known: the zip doesn't exist yet
    Assert.EndsWith(".zip", prepared.FileName);
    Assert.Equal(_root, prepared.SourcePath); // the folder itself, not a staged temp zip built up front
  }

  [Fact]
  public async Task ZipDirectory_StreamsAFolderIncludingNestedFiles()
  {
    await File.WriteAllTextAsync(Path.Combine(_root, "top.txt"), "top", Cancel);
    var nested = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
    await File.WriteAllTextAsync(Path.Combine(nested, "inner.txt"), "inner", Cancel);

    var names = EntryNames(await Collect(_files.ZipDirectory(_root, Cancel)));

    Assert.Contains("top.txt", names);
    Assert.Contains("sub/inner.txt", names);
  }

  private static List<string> EntryNames(byte[] zipBytes)
  {
    using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
    return zip.Entries.Select(x => x.FullName).ToList();
  }

  private static async Task<byte[]> Collect(IAsyncEnumerable<byte[]> chunks)
  {
    using var buffer = new MemoryStream();
    await foreach (var chunk in chunks)
    {
      buffer.Write(chunk);
    }

    return buffer.ToArray();
  }

  private static async IAsyncEnumerable<byte[]> Chunks(params byte[][] chunks)
  {
    foreach (var chunk in chunks)
    {
      yield return chunk;
      await Task.Yield();
    }
  }

  private static async IAsyncEnumerable<byte[]> FailingChunks()
  {
    yield return [1, 2, 3];
    await Task.Yield();
    throw new IOException("Simulated failure partway through the upload.");
  }

  public void Dispose()
  {
    try
    {
      Directory.Delete(_root, recursive: true);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
  }
}
