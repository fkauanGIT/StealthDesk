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
