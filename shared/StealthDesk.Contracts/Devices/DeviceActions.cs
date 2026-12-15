using MessagePack;

namespace StealthDesk.Contracts.Devices;

/// <summary>
/// What the signed-in user may do on one device they may read, so the web client shows only the actions they can
/// use. The server checks each action again when it is used.
/// </summary>
/// <param name="SeeDesktop">Start remote control and see the desktop.</param>
/// <param name="ControlDesktop">Use the mouse and keyboard during remote control.</param>
/// <param name="UseSecureScreens">See and use UAC prompts and the lock screen.</param>
/// <param name="BlockInput">Block the device's own mouse and keyboard during remote control.</param>
/// <param name="SeeDesktopPreview">See a still picture of the device's current desktop, without starting remote control.</param>
/// <param name="BrowseFiles">Browse the device's filesystem.</param>
/// <param name="UploadFiles">Upload a file to the device's filesystem.</param>
/// <param name="ManagePower">Restart or shut down the device.</param>
/// <param name="SendWake">Wake the device over the network when it's offline.</param>
/// <param name="ReadLogs">View or download the agent's own log files.</param>
/// <param name="ManageUpdates">Ask the agent to try a failed update again.</param>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record DeviceActions(
  bool UseTerminal,
  bool SeeDesktop = false,
  bool ControlDesktop = false,
  bool UseSecureScreens = false,
  bool SendCtrlAltDel = false,
  bool ReadClipboard = false,
  bool WriteClipboard = false,
  bool BlockInput = false,
  bool SeeDesktopPreview = false,
  bool BrowseFiles = false,
  bool UploadFiles = false,
  bool ManagePower = false,
  bool SendWake = false,
  bool ReadLogs = false,
  bool ManageUpdates = false);
