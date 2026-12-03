using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using StealthDesk.Agent.Core.Files;

namespace StealthDesk.Agent.Tests;

/// <summary>An upload leaves the file with the permissions it would have had if written in place.</summary>
public class FileManagerPermissionTests : IDisposable
{
  private readonly string _root = Path.Combine(Path.GetTempPath(), $"sd-permissions-{Guid.NewGuid():N}");
  private readonly FileManager _files = new(NullLogger<FileManager>.Instance);
  private CancellationToken Cancel => TestContext.Current.CancellationToken;

  public FileManagerPermissionTests() => Directory.CreateDirectory(_root);

  public void Dispose() => Directory.Delete(_root, recursive: true);

  [Fact]
  public async Task ANewFile_GetsItsFoldersPermissions()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows permissions.");
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    // A rule the folder passes on to its files, and that the temp folder doesn't have.
    var folder = new DirectoryInfo(_root);
    var security = folder.GetAccessControl();
    security.AddAccessRule(new FileSystemAccessRule(
      Everyone(), FileSystemRights.Read, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    folder.SetAccessControl(security);
    var path = Path.Combine(_root, "new.txt");

    await _files.WriteFile(path, Chunks(), overwrite: false, Cancel);

    Assert.True(EveryoneCanRead(path));
  }

  [Fact]
  public async Task AnOverwrittenFile_KeepsItsPermissions()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows permissions.");
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    var path = Path.Combine(_root, "existing.txt");
    await File.WriteAllTextAsync(path, "before", Cancel);
    var file = new FileInfo(path);
    var security = file.GetAccessControl();
    security.AddAccessRule(new FileSystemAccessRule(Everyone(), FileSystemRights.Read, AccessControlType.Allow));
    file.SetAccessControl(security);

    await _files.WriteFile(path, Chunks(), overwrite: true, Cancel);

    Assert.True(EveryoneCanRead(path));
  }

  [SupportedOSPlatform("windows")]
  private static SecurityIdentifier Everyone() => new(WellKnownSidType.WorldSid, null);

  [SupportedOSPlatform("windows")]
  private static bool EveryoneCanRead(string path) =>
    new FileInfo(path).GetAccessControl()
      .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
      .Cast<FileSystemAccessRule>()
      .Any(x => x.IdentityReference == Everyone() && x.FileSystemRights.HasFlag(FileSystemRights.Read));

  private static async IAsyncEnumerable<byte[]> Chunks()
  {
    await Task.Yield();
    yield return [1, 2, 3];
  }
}
