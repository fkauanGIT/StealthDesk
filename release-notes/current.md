# vX.Y.Z — Name

What the next release brings, written as each change lands. The heading becomes the release's title: before
tagging, give it the version, which has to match the tag and Directory.Build.props.

## Signed agent builds

Releases now sign the Windows agent with the project's own key, and the server serves the signature next to the
download. It is the groundwork for agents that update themselves.

## Updating agents

`StealthDesk.Agent.exe update` replaces an installed agent without an installer key. If the new agent isn't accepted by
the server within 2 minutes, the one that was there comes back.
