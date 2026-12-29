# v1.8.1 — Clearer upload errors

## Fixed

- The file manager no longer guesses why an upload or new folder was refused. When the server
  explains the reason, that explanation is shown as-is; a refusal that would previously be
  reported as "a file with that name already exists" now carries the server's real message.
- An upload or new folder that fails because the device can't be reached no longer claims the
  device "went offline" — it now reads "isn't available".
