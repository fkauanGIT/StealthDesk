# v1.6.2 — Tidy offline preview

## Fixes

- A device's desktop preview no longer leaves a broken thumbnail on the details page when the device is offline. The
  preview hid itself through an inline script that the Content-Security-Policy refused, so it never ran; the hiding now
  lives in the app's bundled script, which the policy allows
  ([#403](https://github.com/fkauanGIT/StealthDesk/issues/403)).
