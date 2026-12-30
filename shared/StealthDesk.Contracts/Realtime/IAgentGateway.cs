using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.DesktopClients;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.RemoteControl;
using StealthDesk.Contracts.Terminal;

namespace StealthDesk.Contracts.Realtime;

/// <summary>Calls an agent makes on the server over the realtime connection.</summary>
public interface IAgentGateway
{
  /// <summary>Stores the signed report and marks the device online.</summary>
  Task<GatewayReply<ReportReceipt>> SubmitReport(SignedEnvelope<DeviceReport> envelope);

  /// <summary>
  /// Records the agent's last failed self-update, signed on its own so the heartbeat report stays unchanged. The
  /// server verifies it against the device's known key and keeps it until the device runs that version or a newer one.
  /// Answered true once stored.
  /// </summary>
  Task<GatewayReply<bool>> SubmitUpdateFailure(SignedEnvelope<UpdateFailureReport> envelope);

  /// <summary>
  /// Output of a terminal session, for the browser that opened it. The server delivers it only to that browser, and
  /// only when the session was opened on this agent's device; anything else is dropped.
  /// </summary>
  Task SendTerminalOutput(TerminalOutput output);

  /// <summary>
  /// A file's bytes, following an accepted <see cref="IAgentCallbacks.StartFileDownload"/>, matched to it by
  /// <paramref name="transferId"/>. Chunks for a transfer the server no longer knows about (abandoned, or never
  /// started) are read to completion and dropped.
  /// </summary>
  Task SendFileChunks(Guid transferId, IAsyncEnumerable<byte[]> chunks);

  /// <summary>
  /// Streams the bytes of an upload the server began, following an accepted
  /// <see cref="IAgentCallbacks.StartFileUpload"/>, matched to it by <paramref name="transferId"/>. A transfer id
  /// the server no longer knows about (abandoned, or never started) yields nothing.
  /// </summary>
  IAsyncEnumerable<byte[]> ReadUploadChunks(Guid transferId, CancellationToken cancellationToken);

  /// <summary>
  /// How an upload finished once the agent was done writing it, matched by <paramref name="transferId"/>: null for
  /// success, a message for failure. There is no separate confirmation call for success: this is it.
  /// </summary>
  Task ReportUploadResult(Guid transferId, string? error);
}

/// <summary>
/// Calls the server makes on a connected agent, each answered with a <see cref="GatewayReply{T}"/>. The cancellation
/// token isn't sent: it lets the server stop waiting for an answer.
/// </summary>
public interface IAgentCallbacks
{
  /// <summary>The version of the agent answering: a harmless call that proves the server can reach it.</summary>
  Task<GatewayReply<string>> GetAgentVersion(CancellationToken cancellationToken);

  /// <summary>
  /// Has the agent check its server for a newer build and install it now, even if it had stopped retrying this
  /// version. Answered true when the agent updates itself, so the installed service never answers (it is replaced);
  /// false when there was nothing newer to install or this agent doesn't update itself.
  /// </summary>
  Task<GatewayReply<bool>> RetryUpdate(CancellationToken cancellationToken);

  /// <summary>
  /// Starts a terminal session with this id, which sends its banner and first prompt through
  /// <see cref="IAgentGateway.SendTerminalOutput"/> before the answer. A session already running is left as it is.
  /// </summary>
  Task<GatewayReply<Guid>> OpenTerminal(Guid terminalId, CancellationToken cancellationToken);

  /// <summary>A line typed in the terminal: the answer to a question waiting, or the next command.</summary>
  Task<GatewayReply<TerminalInputReceipt>> SendTerminalInput(Guid terminalId, string line, CancellationToken cancellationToken);

  /// <summary>Completions for what is typed in the session; refused while a command runs.</summary>
  Task<GatewayReply<TerminalCompletions>> GetTerminalCompletions(Guid terminalId, TerminalCompletionRequest request, CancellationToken cancellationToken);

  /// <summary>Ends the session, stopping what it runs; its last output says so. Refused for one that isn't running.</summary>
  Task<GatewayReply<Guid>> CloseTerminal(Guid terminalId, CancellationToken cancellationToken);

  /// <summary>The Windows sessions with a desktop client connected to this agent, which a remote control session can show.</summary>
  Task<GatewayReply<IReadOnlyList<RemoteDesktopSession>>> GetDesktopSessions(CancellationToken cancellationToken);

  /// <summary>
  /// Has the desktop client of the request's Windows session join the relay session. Answered with the relay session's
  /// id once the client took the request, before it joins: the other end joins only after the answer.
  /// </summary>
  Task<GatewayReply<Guid>> StartRemoteControl(RemoteControlRequest request, CancellationToken cancellationToken);

  /// <summary>One still picture of the device's current desktop, without starting a remote control session.</summary>
  Task<GatewayReply<DesktopPreview>> GetDesktopPreview(CancellationToken cancellationToken);

  /// <summary>A directory's immediate contents, for the file manager. The device's own drive when <paramref name="path"/> is empty.</summary>
  Task<GatewayReply<DirectoryListing>> ListDirectory(string path, CancellationToken cancellationToken);

  /// <summary>
  /// Starts downloading whatever is at <paramref name="path"/>: a file as-is, or a folder zipped by the agent first.
  /// The answer carries its size and name (the folder's own name with ".zip" added); its bytes follow separately
  /// through <see cref="IAgentGateway.SendFileChunks"/>, matched to this call by <paramref name="transferId"/>,
  /// which the server generates before asking. A path that isn't a file or folder the agent can read, or a folder
  /// that couldn't be zipped, answers with <see cref="FileDownloadInfo.Exists"/> false, and no bytes follow.
  /// </summary>
  Task<GatewayReply<FileDownloadInfo>> StartFileDownload(Guid transferId, string path, CancellationToken cancellationToken);

  /// <summary>
  /// Starts receiving an upload into <paramref name="directoryPath"/> as <paramref name="fileName"/>. Answered
  /// right away, before any byte arrives: refused if the directory doesn't exist, or the file already does and
  /// <paramref name="overwrite"/> is false. Once accepted, the agent pulls the bytes itself through
  /// <see cref="IAgentGateway.ReadUploadChunks"/> and reports how it went through
  /// <see cref="IAgentGateway.ReportUploadResult"/>, both matched by <paramref name="transferId"/>, which the
  /// server generates before asking.
  /// </summary>
  Task<GatewayReply<Guid>> StartFileUpload(
    Guid transferId,
    string directoryPath,
    string fileName,
    bool overwrite,
    CancellationToken cancellationToken);

  /// <summary>
  /// Creates an empty directory named <paramref name="name"/> inside <paramref name="directoryPath"/>. Refused if
  /// the parent doesn't exist, or something with that name is already there. Answered with the new directory's
  /// full path on success.
  /// </summary>
  Task<GatewayReply<string>> CreateDirectory(string directoryPath, string name, CancellationToken cancellationToken);

  /// <summary>Deletes whatever is at <paramref name="path"/>: a file, or a directory with all of its contents.</summary>
  Task<GatewayReply<bool>> DeleteEntry(string path, CancellationToken cancellationToken);

  /// <summary>Restarts or shuts down the device. Answered before the machine actually goes, if it does at all.</summary>
  Task<GatewayReply<bool>> ChangePowerState(PowerAction action, CancellationToken cancellationToken);

  /// <summary>
  /// Broadcasts a Wake-on-LAN magic packet for each of <paramref name="macAddresses"/> onto this agent's own
  /// network, to wake another device that shares it. Not the target's own agent: that one is offline, which is why
  /// it was asked. All of the target's addresses are sent in this one call so a neighbor is only contacted once.
  /// Accepted when at least one packet went out.
  /// </summary>
  Task<GatewayReply<bool>> SendWakePacket(IReadOnlyList<string> macAddresses, CancellationToken cancellationToken);

  /// <summary>The agent's own log files (its own, and any desktop client session's), grouped by what wrote them.</summary>
  Task<GatewayReply<IReadOnlyList<LogFileGroup>>> ListLogFiles(CancellationToken cancellationToken);

  /// <summary>
  /// Starts downloading one of the files <see cref="ListLogFiles"/> listed, matched by its exact name; refused for
  /// any other name, so this can't become a way to read a file outside the log folder. Its bytes follow separately
  /// through <see cref="IAgentGateway.SendFileChunks"/>, matched to this call by <paramref name="transferId"/>,
  /// which the server generates before asking.
  /// </summary>
  Task<GatewayReply<FileDownloadInfo>> StartLogFileDownload(Guid transferId, string fileName, CancellationToken cancellationToken);
}
