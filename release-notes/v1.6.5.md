# v1.6.5 — Steadier remote control and file transfers

## Fixes

- A remote session no longer risks freezing when a viewer toggles the input block or the privacy screen, or fetches
  the clipboard. The reply to those controls was sent on a path that could wait for an acknowledgement the very loop
  sending it was responsible for reading, deadlocking the session; those replies now bypass that wait
  ([#322](https://github.com/fkauanGIT/StealthDesk/issues/322)).
- Fetching a remote device's clipboard no longer returns garbled text. The clipboard handle was read as if it were a
  pointer; it is now locked first, so the real text comes back
  ([#324](https://github.com/fkauanGIT/StealthDesk/issues/324)).
- A remote session that ends because its connection broke no longer leaves the device capturing its screen. When the
  session's stream ended in any way other than a clean stop, its capture loops kept running; they are now stopped
  whenever the session ends ([#325](https://github.com/fkauanGIT/StealthDesk/issues/325)).
- Ending one viewer's remote session no longer turns off the privacy screen or the input block that another viewer
  still has on. Each is now tracked per session and only lifted once the last session using it ends
  ([#323](https://github.com/fkauanGIT/StealthDesk/issues/323)).
- A slow upload or a refused remote-control connection now shows a message instead of the app's unhandled-error bar.
  Uploads no longer time out at 100 seconds, and a relay that refuses the viewer ends the session view with its
  reason ([#321](https://github.com/fkauanGIT/StealthDesk/issues/321)).
- An upload to a device no longer hangs until the browser gives up when the device can't save it: the request now
  ends with the device's own error as soon as it reports one. Names Windows can't store faithfully (containing
  `< > : " | ? *`, ending in a space or a dot, or reserved such as `CON`) are refused up front with a clear message,
  so a name with a `:` can no longer slip a file into an alternate data stream and report success
  ([#320](https://github.com/fkauanGIT/StealthDesk/issues/320)).
