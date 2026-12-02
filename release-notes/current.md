# vX.Y.Z — Name

What the next release brings, written as each change lands. The heading becomes the release's title: before
tagging, give it the version, which has to match the tag and Directory.Build.props.

## Fixes

- A value typed by a user can no longer add lines of its own to the server log: line breaks are removed from emails,
  file paths and the other values CodeQL flagged before they're logged.
