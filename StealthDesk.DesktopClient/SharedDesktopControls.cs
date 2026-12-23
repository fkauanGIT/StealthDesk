using StealthDesk.RemoteControl;
using StealthDesk.RemoteControl.Input;

namespace StealthDesk.DesktopClient;

/// <summary>
/// The privacy screen and input block of one desktop, which several sessions share. Each stays on while any session
/// that turned it on is still there, so one session ending doesn't lift what another still holds. Calls are serialized,
/// as the screen and the injector are process-wide.
/// </summary>
internal sealed class SharedDesktopControls(IPrivacyScreen privacyScreen, IInputInjector injector)
{
  private readonly Lock _gate = new();
  private readonly HashSet<Guid> _privacyOwners = [];
  private readonly HashSet<Guid> _blockOwners = [];

  /// <summary>Turns the privacy screen on or off for a session; returns the state now in effect for the desktop.</summary>
  public bool SetPrivacyScreen(Guid session, bool active)
  {
    lock (_gate)
    {
      Hold(_privacyOwners, session, active);
      return privacyScreen.SetActive(_privacyOwners.Count > 0);
    }
  }

  /// <summary>Blocks or unblocks the device's input for a session; returns the state now in effect for the desktop.</summary>
  public bool SetBlockInput(Guid session, bool active)
  {
    lock (_gate)
    {
      Hold(_blockOwners, session, active);
      return injector.SetBlockInput(_blockOwners.Count > 0);
    }
  }

  /// <summary>Drops a session's hold on both when it ends, turning each off only if it held the last one.</summary>
  public void Release(Guid session)
  {
    lock (_gate)
    {
      if (_privacyOwners.Remove(session))
      {
        privacyScreen.SetActive(_privacyOwners.Count > 0);
      }

      if (_blockOwners.Remove(session))
      {
        injector.SetBlockInput(_blockOwners.Count > 0);
      }
    }
  }

  private static void Hold(HashSet<Guid> owners, Guid session, bool active)
  {
    if (active)
    {
      owners.Add(session);
    }
    else
    {
      owners.Remove(session);
    }
  }
}
