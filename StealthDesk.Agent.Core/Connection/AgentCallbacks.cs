using Microsoft.Extensions.Logging;
using StealthDesk.Agent.Core.DesktopClients;
using StealthDesk.Agent.Core.Files;
using StealthDesk.Agent.Core.Inventory;
using StealthDesk.Agent.Core.LogFiles;
using StealthDesk.Agent.Core.Power;
using StealthDesk.Agent.Core.Terminal;
using StealthDesk.Agent.Core.Wake;
using StealthDesk.Contracts.DesktopClients;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.Realtime;
using StealthDesk.Contracts.RemoteControl;
using StealthDesk.Contracts.Terminal;
using StealthDesk.Core;
using StealthDesk.Realtime;

namespace StealthDesk.Agent.Core.Connection;

/// <summary>What the agent does when the server calls it.</summary>
public sealed class AgentCallbacks(
  ITerminalSessions terminals,
  DesktopClientRemoteControl remoteControl,
  IFileManager files,
  IPowerControl power,
  IWakeSender wake,
  ILogFiles logs,
  IRealtimeChannel<IAgentGateway> channel,
  Updates.ISelfUpdater selfUpdater,
  ILogger<AgentCallbacks> logger) : IAgentCallbacks
{
  public Task<GatewayReply<string>> GetAgentVersion(CancellationToken cancellationToken) =>
    Task.FromResult(GatewayReply.Accept(PortableInventory.AgentVersion));

  public async Task<GatewayReply<bool>> RetryUpdate(CancellationToken cancellationToken)
  {
    // If an update starts, the installed service is replaced and never actually returns this answer.
    var started = await selfUpdater.RetryNowAsync(cancellationToken);
    return GatewayReply.Accept(started);
  }

  public async Task<GatewayReply<Guid>> OpenTerminal(Guid terminalId, CancellationToken cancellationToken) =>
    Reply(await terminals.OpenAsync(terminalId, cancellationToken));

  public Task<GatewayReply<TerminalInputReceipt>> SendTerminalInput(Guid terminalId, string line, CancellationToken cancellationToken) =>
    Task.FromResult(Reply(terminals.Send(terminalId, line)));

  public Task<GatewayReply<TerminalCompletions>> GetTerminalCompletions(Guid terminalId, TerminalCompletionRequest request, CancellationToken cancellationToken) =>
    Task.FromResult(Reply(terminals.Complete(terminalId, request)));

  public Task<GatewayReply<Guid>> CloseTerminal(Guid terminalId, CancellationToken cancellationToken)
  {
    // Told apart so the server can let go of a session this agent no longer has, e.g. after a restart.
    if (!terminals.Running.Contains(terminalId))
    {
      return Task.FromResult(GatewayReply.Refuse<Guid>("The terminal session has ended."));
    }

    terminals.Close(terminalId);
    return Task.FromResult(GatewayReply.Accept(terminalId));
  }

  public async Task<GatewayReply<IReadOnlyList<RemoteDesktopSession>>> GetDesktopSessions(CancellationToken cancellationToken) =>
    GatewayReply.Accept(await remoteControl.SessionsAsync(cancellationToken));

  public async Task<GatewayReply<Guid>> StartRemoteControl(RemoteControlRequest request, CancellationToken cancellationToken) =>
    Reply(await remoteControl.StartAsync(request, cancellationToken));

  public async Task<GatewayReply<DesktopPreview>> GetDesktopPreview(CancellationToken cancellationToken) =>
    Reply(await remoteControl.PreviewAsync(cancellationToken));

  public Task<GatewayReply<DirectoryListing>> ListDirectory(string path, CancellationToken cancellationToken) =>
    Task.FromResult(GatewayReply.Accept(files.ListDirectory(path)));

  public Task<GatewayReply<FileDownloadInfo>> StartFileDownload(Guid transferId, string path, CancellationToken cancellationToken)
  {
    var prepared = files.PrepareDownload(path);
    if (prepared.Exists)
    {
      // Not awaited: the bytes race the answer over a separate hub call, matched by transferId. A folder is zipped
      // on the fly as the bytes are pulled; a plain file is read as-is. Neither blocks this answer.
      var chunks = prepared.IsDirectory
        ? files.ZipDirectory(prepared.SourcePath, CancellationToken.None)
        : files.ReadFile(prepared.SourcePath, CancellationToken.None);
      _ = SendFileAsync(transferId, prepared.SourcePath, chunks);
    }

    return Task.FromResult(GatewayReply.Accept(new FileDownloadInfo(prepared.Exists, prepared.FileName, prepared.SizeBytes)));
  }

  private async Task SendFileAsync(Guid transferId, string sourcePath, IAsyncEnumerable<byte[]> chunks)
  {
    try
    {
      // SignalR cancels this enumeration once the server stops reading (the download finished, was refused, or hit
      // the size limit); that's how a folder's on-the-fly zip stops building. Nothing is staged on disk to clean up.
      await channel.Server.SendFileChunks(transferId, chunks);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Failed to send {Path} for transfer {TransferId}.", sourcePath, transferId);
    }
  }

  public Task<GatewayReply<Guid>> StartFileUpload(
    Guid transferId,
    string directoryPath,
    string fileName,
    bool overwrite,
    CancellationToken cancellationToken)
  {
    var prepared = files.PrepareUpload(directoryPath, fileName, overwrite);
    if (!prepared.Accepted)
    {
      return Task.FromResult(GatewayReply.Refuse<Guid>(prepared.Error!));
    }

    // Not awaited: the bytes are pulled, and the final outcome reported, over separate hub calls, both matched by
    // transferId. This answer only says the upload may begin.
    _ = ReceiveFileAsync(transferId, prepared.TargetPath, overwrite);
    return Task.FromResult(GatewayReply.Accept(transferId));
  }

  private async Task ReceiveFileAsync(Guid transferId, string targetPath, bool overwrite)
  {
    string? error = null;
    try
    {
      await files.WriteFile(targetPath, channel.Server.ReadUploadChunks(transferId, CancellationToken.None), overwrite, CancellationToken.None);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Failed to receive upload {TransferId} into {Path}.", transferId, targetPath);
      error = "The device couldn't save the file.";
    }

    try
    {
      await channel.Server.ReportUploadResult(transferId, error);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Failed to report the outcome of upload {TransferId}.", transferId);
    }
  }

  public Task<GatewayReply<string>> CreateDirectory(string directoryPath, string name, CancellationToken cancellationToken)
  {
    var result = files.CreateDirectory(directoryPath, name);
    return Task.FromResult(result.Accepted ? GatewayReply.Accept(result.TargetPath) : GatewayReply.Refuse<string>(result.Error!));
  }

  public Task<GatewayReply<bool>> DeleteEntry(string path, CancellationToken cancellationToken)
  {
    var result = files.DeleteEntry(path);
    return Task.FromResult(result.Accepted ? GatewayReply.Accept(true) : GatewayReply.Refuse<bool>(result.Error!));
  }

  public async Task<GatewayReply<bool>> ChangePowerState(PowerAction action, CancellationToken cancellationToken) =>
    Reply(await power.ChangeState(action));

  public async Task<GatewayReply<bool>> SendWakePacket(IReadOnlyList<string> macAddresses, CancellationToken cancellationToken)
  {
    // The server sends every address the target is known by in one call, so loop here: one magic packet per MAC.
    // Accepted when at least one went out; the server only needs one neighbor to reach the target.
    var sent = false;
    var lastError = "No magic packet could be sent.";
    foreach (var macAddress in macAddresses)
    {
      var outcome = await wake.SendMagicPacket(macAddress);
      if (outcome.Succeeded)
      {
        sent = true;
      }
      else
      {
        lastError = outcome.Error;
      }
    }

    return sent ? GatewayReply.Accept(true) : GatewayReply.Refuse<bool>(lastError);
  }

  public Task<GatewayReply<IReadOnlyList<LogFileGroup>>> ListLogFiles(CancellationToken cancellationToken) =>
    Task.FromResult(GatewayReply.Accept(logs.List()));

  public Task<GatewayReply<FileDownloadInfo>> StartLogFileDownload(Guid transferId, string fileName, CancellationToken cancellationToken)
  {
    var prepared = logs.PrepareDownload(fileName);
    if (prepared.Exists)
    {
      // Not awaited: the bytes race the answer over a separate hub call, matched by transferId, the same as a
      // file manager download. Reads with logs.ReadFile, not files.ReadFile: today's file is still open for the
      // agent's own logger to append to, which only the more permissive sharing that one opens with tolerates.
      _ = SendFileAsync(transferId, prepared.SourcePath, logs.ReadFile(prepared.SourcePath, CancellationToken.None));
    }

    return Task.FromResult(GatewayReply.Accept(new FileDownloadInfo(prepared.Exists, prepared.FileName, prepared.SizeBytes)));
  }

  private static GatewayReply<T> Reply<T>(Outcome<T> outcome) =>
    outcome.Succeeded ? GatewayReply.Accept(outcome.Value!) : GatewayReply.Refuse<T>(outcome.Error);
}
