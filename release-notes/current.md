# vX.Y.Z — Name

What the next release brings, written as each change lands. The heading becomes the release's title: before
tagging, give it the version, which has to match the tag and Directory.Build.props.

## Fixes

- A failed upload no longer leaves a partial file, or destroys the file it was overwriting. The fix is in the agent:
  update it by running its install command again.
- Uploads over about 28.6 MB no longer fail. Behind nginx, see the reverse proxy guide.
- A value typed by a user can no longer add lines of its own to the server log: line breaks are removed from emails,
  file paths and the other values CodeQL flagged before they're logged.
- The server log no longer has full email addresses: an account is named by its id, and an address without one is
  masked, e.g. `m***@example.com`, also inside an SMTP error. The one exception is Development with sending
  disabled, where the logged links stand in for the email and may carry the address.
