# v1.3.1 — Upload and log fixes

## Before updating an agent

A reinstall that fails midway removes the agent that was working, and the device stays offline until someone runs the
install command on it again ([#316](https://github.com/fkauanGIT/StealthDesk/issues/316)). Before running it, close any
terminal or Explorer window open in the agent's install folder, such as `C:\Program Files\StealthDesk\default`, and
make sure someone can reach the machine.

## Fixes

- A failed upload no longer leaves a partial file, or destroys the file it was overwriting. The fix is in the agent:
  update it by running its install command again.
- Uploads over about 28.6 MB no longer fail. Behind nginx, see the reverse proxy guide.
- A value typed by a user can no longer add lines of its own to the server log: line breaks are removed from emails,
  file paths and the other values CodeQL flagged before they're logged.
- The server log no longer has full email addresses: an account is named by its id, and an address without one is
  masked, e.g. `m***@example.com`, also inside an SMTP error. The one exception is Development with sending
  disabled, where the logged links stand in for the email and may carry the address.
