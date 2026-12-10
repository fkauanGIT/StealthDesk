using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using StealthDesk.Agent.Windows.Service;

namespace StealthDesk.Agent.Tests;

/// <summary>The data folder of an installed agent holds the device key: only administrators and SYSTEM may read it.</summary>
public sealed class DataFolderSecurityTests : IDisposable
{
  private readonly string _folder = Path.Combine(Path.GetTempPath(), $"stealthdesk-acl-{Guid.NewGuid():N}");

  public void Dispose()
  {
    if (OperatingSystem.IsWindows() && Directory.Exists(_folder))
    {
      // The owner may always change the permissions back, and then delete what it couldn't read.
      var open = new DirectorySecurity();
      open.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
      new DirectoryInfo(_folder).SetAccessControl(open);
      Directory.Delete(_folder, recursive: true);
    }
  }

  [Fact]
  [SupportedOSPlatform("windows")]
  public void AProtectedFolder_GrantsAdministratorsAndSystemOnly_AndInheritsNothing()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
    Assert.SkipUnless(AgentInstaller.IsElevated(), "Taking ownership of the folder needs an administrator.");

    DataFolderSecurity.Protect(_folder);

    var (_, allowed, inheritsFromParent) = DataFolderSecurity.Describe(_folder);
    Assert.False(inheritsFromParent);
    Assert.Equal(
      new[] { DataFolderSecurity.Administrators, DataFolderSecurity.LocalSystem }.Order(),
      allowed.Order());
  }

  [Fact]
  [SupportedOSPlatform("windows")]
  public void AProtectedFolder_IsOwnedByAdministrators_NotWhoeverCreatedIt()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
    Assert.SkipUnless(AgentInstaller.IsElevated(), "Taking ownership of the folder needs an administrator.");

    // Pretend an unprivileged user got there first: create the folder owned by someone other than
    // the Administrators group. The current user stands in for that intruder.
    using var currentUser = WindowsIdentity.GetCurrent();
    var intruder = currentUser.User!;
    Assert.NotEqual(DataFolderSecurity.Administrators, intruder);

    Directory.CreateDirectory(_folder);
    var before = new DirectorySecurity();
    before.SetOwner(intruder);
    new DirectoryInfo(_folder).SetAccessControl(before);
    Assert.Equal(intruder, DataFolderSecurity.Describe(_folder).Owner);

    DataFolderSecurity.Protect(_folder);

    // The owner may always rewrite the permissions, so protecting the folder must take ownership too.
    Assert.Equal(DataFolderSecurity.Administrators, DataFolderSecurity.Describe(_folder).Owner);
  }

  [Fact]
  [SupportedOSPlatform("windows")]
  public void FilesWrittenLater_TakeTheFoldersPermissions()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
    Assert.SkipUnless(AgentInstaller.IsElevated(), "Writing into the protected folder needs an administrator.");

    DataFolderSecurity.Protect(_folder);
    var file = Path.Combine(_folder, "logs", "agent.log");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "secret");

    var rules = new FileInfo(file).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
      .OfType<FileSystemAccessRule>()
      .Select(x => (System.Security.Principal.SecurityIdentifier)x.IdentityReference)
      .Distinct()
      .Order();
    Assert.Equal(new[] { DataFolderSecurity.Administrators, DataFolderSecurity.LocalSystem }.Order(), rules);
  }

  [Fact]
  [SupportedOSPlatform("windows")]
  public void WithoutAdministratorRights_TheKeyCantBeRead()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
    Assert.SkipWhen(AgentInstaller.IsElevated(), "Run without administrator rights: an administrator may read the folder.");

    // Protect also takes ownership, which needs an administrator; this test only proves the OS enforces
    // the access list it writes, so it applies that same Administrators-and-SYSTEM-only list directly.
    Directory.CreateDirectory(_folder);
    var security = new DirectorySecurity();
    security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
    foreach (var identity in new[] { DataFolderSecurity.Administrators, DataFolderSecurity.LocalSystem })
    {
      security.AddAccessRule(new FileSystemAccessRule(
        identity,
        FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
        PropagationFlags.None,
        AccessControlType.Allow));
    }
    new DirectoryInfo(_folder).SetAccessControl(security);

    Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(_folder));
    Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(Path.Combine(_folder, "agent-settings.json"), "{}"));
  }
}
