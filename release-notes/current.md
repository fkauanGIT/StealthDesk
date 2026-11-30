# v1.3 — Remote logs

What the next release brings, written as each change lands. The heading becomes the release's title: before
tagging, give it the version, which has to match the tag and Directory.Build.props.

## What's in it

**Remote logs**
- View or download a device's own log files from its page, under a new `device.logs.read` permission: the
  agent's own rolling daily log, and any desktop client session's, grouped by what wrote them
- A filter box to narrow a log file's content to matching lines, client-side
