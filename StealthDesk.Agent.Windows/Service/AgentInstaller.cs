using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;
using StealthDesk.Agent.Core.Heartbeat;
using StealthDesk.Branding;

namespace StealthDesk.Agent.Windows.Service;

/// <summary>
/// Installs the agent as a Windows service and removes it again. Install copies the agent to its install folder,
/// joins the server from there with the installer key (so the service itself never holds the key), creates the
/// service and its Apps entry and starts it. Uninstall removes all of that, the device's identity included.
/// </summary>
[SupportedOSPlatform("windows")]
public class AgentInstaller(AgentInstallation installation, TextWriter output, IServiceManager services)
{
  private const int Failed = 1;
  private static readonly string CopyPrefix = $"{Brand.DataFolderName}-agent-";
  private static readonly TimeSpan DeleteRetry = TimeSpan.FromSeconds(2);

  // How long an updated agent has to be accepted by its server before the one it replaced comes back.
  private static readonly TimeSpan AcceptTimeout = TimeSpan.FromMinutes(2);

  /// <summary>
  /// Joins the server with the given settings folder and returns null once the server accepted the device, or why it
  /// didn't. Runs the agent in this process until then.
  /// </summary>
  public delegate Task<string?> Join(CancellationToken cancellationToken);

  public static bool IsElevated()
  {
    using var identity = WindowsIdentity.GetCurrent();
    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
  }

  // Overridable so a test can drive install/uninstall without an elevated process or real OS side effects.
  protected virtual bool Elevated() => IsElevated();

  protected virtual void ProtectDataFolder() => DataFolderSecurity.Protect(installation.DataFolder);

  /// <summary>Whether this process runs from the install folder, which install and uninstall replace or delete.</summary>
  public bool RunsFromInstallFolder(string startupFolder) =>
    string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(startupFolder)), Path.TrimEndingDirectorySeparator(installation.InstallFolder), StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// Copies the agent out of its install folder and runs the same command from the copy, which then may replace or
  /// delete the folder. The copy deletes itself after uninstalling.
  /// </summary>
  public int ContinueFromACopy(string executable, IEnumerable<string> arguments)
  {
    var copy = Path.Combine(Path.GetTempPath(), $"{CopyPrefix}{Guid.NewGuid():N}");
    AgentFiles.Copy(executable, copy);

    var start = new ProcessStartInfo(Path.Combine(copy, installation.ExecutableName)) { UseShellExecute = false };
    foreach (var argument in arguments)
    {
      start.ArgumentList.Add(argument);
    }

    Process.Start(start);
    output.WriteLine($"Continuing from a copy in {copy}, so the install folder can be replaced.");
    return 0;
  }

  /// <summary>Replaces an installed agent's files, keeping the device's identity: it joined already, so no key.</summary>
  public async Task<int> UpdateAsync(string executable, Join join, CancellationToken cancellationToken)
  {
    if (!services.Exists(installation.ServiceName))
    {
      output.WriteLine($"There is no {installation.ServiceName} service to update: use install.");
      return Failed;
    }

    return await InstallAsync(executable, join, cancellationToken);
  }

  /// <param name="executable">The agent being installed: it, or its folder's files for a regular build, are copied.</param>
  public async Task<int> InstallAsync(string executable, Join join, CancellationToken cancellationToken)
  {
    if (!Elevated())
    {
      output.WriteLine("Install needs an administrator: run it from an elevated terminal.");
      return Failed;
    }

    var existingData = Directory.Exists(installation.DataFolder);
    var existingService = services.Exists(installation.ServiceName);
    try
    {
      output.WriteLine($"Installing {installation.DisplayName} in {installation.InstallFolder}.");

      // A running agent would use the same identity: stop it while joining, but keep it until the server accepts.
      services.Stop(installation.ServiceName);
      StopProcessesFromInstallFolder();

      // Before the key pair exists, so it is never written where others can read it.
      ProtectDataFolder();

      output.WriteLine("Joining the server.");
      if (await join(cancellationToken) is { } refusal)
      {
        output.WriteLine($"The server didn't accept this device: {refusal}");
        KeepWhatWasThere(existingService, existingData);
        return Failed;
      }

      await SwapInNewFilesAsync(executable);
      services.CreateOrUpdate(installation, $"Keeps this device connected to its {Brand.Name} server.");
      EnableSecureAttention();
      // Written by the join above too: what counts is the service writing it again.
      var accepted = Path.Combine(installation.DataFolder, AcceptedSignal.FileName);
      if (File.Exists(accepted))
      {
        File.Delete(accepted);
      }

      services.Start(installation.ServiceName);
      if (existingService && !await AppearsAsync(accepted, cancellationToken))
      {
        throw new TimeoutException($"the new agent wasn't accepted by its server within {AcceptTimeout.TotalMinutes} minutes.");
      }

      WriteAppsEntry();
      output.WriteLine($"Installed: the {installation.ServiceName} service is running.");
    }
    catch (Exception ex)
    {
      // Ctrl+C during the acceptance wait cancels too: that still has to put the previous agent back and clear the
      // staged folders, not leave a half-swapped install behind, so cancellation is handled like any other failure.
      output.WriteLine(ex is OperationCanceledException
        ? "Cancelled: putting the agent that was installed back."
        : $"Install failed: {ex.Message}");
      if (existingService)
      {
        RestorePrevious();
      }
      else
      {
        Undo(existingData);
      }

      return Failed;
    }

    // The new agent is running: a leftover that can't be removed doesn't fail the install.
    await TryDeleteFolderAsync(PreviousFolder);
    return 0;
  }

  private static async Task<bool> AppearsAsync(string file, CancellationToken cancellationToken)
  {
    var waited = Stopwatch.StartNew();
    while (!File.Exists(file))
    {
      if (waited.Elapsed > AcceptTimeout)
      {
        return false;
      }

      await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
    }

    return true;
  }

  // Beside the install folder, so moving between them is a rename on the same volume.
  private string NewFolder => installation.InstallFolder + ".new";

  private string PreviousFolder => installation.InstallFolder + ".old";

  // Nothing installed is deleted here: the new files are copied beside it first, then the folders change names. A
  // folder something holds open can't be renamed, which fails with the installed agent still whole.
  private async Task SwapInNewFilesAsync(string executable)
  {
    await DeleteFolderWithRetriesAsync(NewFolder);
    await DeleteFolderWithRetriesAsync(PreviousFolder);
    AgentFiles.Copy(executable, NewFolder);

    if (Directory.Exists(installation.InstallFolder))
    {
      await MoveFolderWithRetriesAsync(installation.InstallFolder, PreviousFolder);
    }

    await MoveFolderWithRetriesAsync(NewFolder, installation.InstallFolder);
  }

  // Puts the agent that was installed back to work, whichever step of the update failed.
  private void RestorePrevious()
  {
    try
    {
      if (Directory.Exists(PreviousFolder))
      {
        services.Stop(installation.ServiceName);
        StopProcessesFromInstallFolder();
        DeleteFolder(installation.InstallFolder);
        Directory.Move(PreviousFolder, installation.InstallFolder);
      }

      DeleteFolder(NewFolder);
      services.Start(installation.ServiceName);
      output.WriteLine("The agent installed before keeps running.");
    }
    catch (Exception ex)
    {
      output.WriteLine($"Couldn't restore the agent installed before: {ex.Message}");
    }
  }

  public async Task<int> UninstallAsync(string startupFolder)
  {
    if (!Elevated())
    {
      output.WriteLine("Uninstall needs an administrator: run it from an elevated terminal.");
      return Failed;
    }

    output.WriteLine($"Uninstalling {installation.DisplayName}.");
    RemoveService();
    StopProcessesFromInstallFolder();
    await DeleteFolderWithRetriesAsync(installation.InstallFolder);
    await DeleteFolderWithRetriesAsync(NewFolder);
    await DeleteFolderWithRetriesAsync(PreviousFolder);
    await DeleteFolderWithRetriesAsync(installation.DataFolder);
    DeleteEmptyParents(installation.InstallFolder);
    DeleteEmptyParents(installation.DataFolder);
    DeleteAppsEntry();
    DisableSecureAttention();
    output.WriteLine("Uninstalled: the service, its files and the device's identity are gone.");

    if (IsACopy(startupFolder))
    {
      DeleteAfterExit(startupFolder);
    }

    return 0;
  }

  private void RemoveService()
  {
    services.Stop(installation.ServiceName);
    services.Delete(installation.ServiceName);
  }

  // A refused join changed nothing yet: an earlier installation runs again as it was, and a new one leaves nothing.
  private void KeepWhatWasThere(bool existingService, bool existingData)
  {
    if (!existingService)
    {
      Undo(existingData);
      return;
    }

    try
    {
      services.Start(installation.ServiceName);
      output.WriteLine("The installed agent keeps running as it was.");
    }
    catch (Exception ex)
    {
      output.WriteLine($"Couldn't start the installed agent again: {ex.Message}");
    }
  }

  private void Undo(bool keepData)
  {
    try
    {
      RemoveService();
      DeleteAppsEntry();
      DisableSecureAttention();
      DeleteFolder(installation.InstallFolder);
      DeleteFolder(NewFolder);
      if (!keepData)
      {
        DeleteFolder(installation.DataFolder);
      }
    }
    catch (Exception ex)
    {
      output.WriteLine($"Couldn't undo everything: {ex.Message}");
    }
  }

  // The agent and its desktop clients, which would hold their files.
  private void StopProcessesFromInstallFolder()
  {
    StopProcesses(installation.ExecutablePath);
    StopProcesses(Path.Combine(installation.InstallFolder, Brand.DesktopClientFolderName, $"{Brand.DesktopClientName}.exe"));
  }

  private static void StopProcesses(string executable)
  {
    foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
    {
      using (process)
      {
        try
        {
          if (process.Id != Environment.ProcessId &&
            string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
          {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(15));
          }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
          // Gone already, or not ours to inspect.
        }
      }
    }
  }

  protected virtual void WriteAppsEntry()
  {
    using var key = Registry.LocalMachine.CreateSubKey(installation.UninstallKeyPath, writable: true);
    var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
    key.SetValue("DisplayName", installation.DisplayName);
    key.SetValue("DisplayVersion", version);
    key.SetValue("Publisher", Brand.Name);
    key.SetValue("DisplayIcon", installation.ExecutablePath);
    key.SetValue("InstallLocation", installation.InstallFolder);
    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
    key.SetValue("UninstallString", installation.UninstallCommandLine);
    key.SetValue("QuietUninstallString", installation.UninstallCommandLine);
    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
  }

  protected virtual void DeleteAppsEntry() => Registry.LocalMachine.DeleteSubKeyTree(installation.UninstallKeyPath, throwOnMissingSubKey: false);

  // Ctrl+Alt+Del from a viewer needs this; a failure here isn't worth failing the install over.
  protected virtual void EnableSecureAttention()
  {
    try
    {
      SecureAttention.Enable();
    }
    catch (Exception ex)
    {
      output.WriteLine($"Couldn't allow Ctrl+Alt+Del (SoftwareSASGeneration): {ex.Message}");
    }
  }

  protected virtual void DisableSecureAttention()
  {
    try
    {
      SecureAttention.Disable();
    }
    catch (Exception ex)
    {
      output.WriteLine($"Couldn't undo the Ctrl+Alt+Del policy: {ex.Message}");
    }
  }

  private static void DeleteFolder(string folder)
  {
    if (Directory.Exists(folder))
    {
      Directory.Delete(folder, recursive: true);
    }
  }

  /// <summary>
  /// Removes the brand's folders above an instance's (<c>StealthDesk\Debug</c>, <c>StealthDesk</c>) once nothing is
  /// left in them, so another instance's files are never touched.
  /// </summary>
  public static void DeleteEmptyParents(string instanceFolder)
  {
    for (var folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(instanceFolder));
      folder is not null && IsBrandFolder(folder) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
      folder = Path.GetDirectoryName(folder))
    {
      Directory.Delete(folder);
    }
  }

  // Only StealthDesk itself or a folder inside it, never Program Files or ProgramData.
  private static bool IsBrandFolder(string folder) =>
    string.Equals(Path.GetFileName(folder), Brand.DataFolderName, StringComparison.OrdinalIgnoreCase) ||
    string.Equals(Path.GetFileName(Path.GetDirectoryName(folder)), Brand.DataFolderName, StringComparison.OrdinalIgnoreCase);

  private async Task TryDeleteFolderAsync(string folder)
  {
    try
    {
      await DeleteFolderWithRetriesAsync(folder);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      output.WriteLine($"Couldn't remove {folder}; the next install or uninstall will: {ex.Message}");
    }
  }

  private async Task MoveFolderWithRetriesAsync(string source, string destination)
  {
    for (var attempt = 1; ; attempt++)
    {
      try
      {
        Directory.Move(source, destination);
        return;
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
      {
        output.WriteLine($"{source} is still in use; trying again.");
        await Task.Delay(DeleteRetry);
      }
    }
  }

  // A process that just exited can hold its files for a moment.
  private async Task DeleteFolderWithRetriesAsync(string folder)
  {
    for (var attempt = 1; ; attempt++)
    {
      try
      {
        DeleteFolder(folder);
        return;
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
      {
        output.WriteLine($"{folder} is still in use; trying again.");
        await Task.Delay(DeleteRetry);
      }
    }
  }

  /// <summary>Whether <paramref name="folder"/> is a copy <see cref="ContinueFromACopy"/> made.</summary>
  public static bool IsACopy(string folder)
  {
    var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    return string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
      Path.GetFileName(full).StartsWith(CopyPrefix, StringComparison.Ordinal);
  }

  // The copy can't delete itself while running: a detached cmd waits for it to exit, then removes it.
  private static void DeleteAfterExit(string folder)
  {
    // cmd.exe reads its own command line, so it gets one written for it rather than escaped argument by argument.
    Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"{folder}\"")
    {
      UseShellExecute = false,
      CreateNoWindow = true,
    });
  }
}
