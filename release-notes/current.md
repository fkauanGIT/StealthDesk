# v1.6.3 — Steadier updates and lighter tokens

## Fixes

- A flaky network no longer strands an agent on an old version. A briefly unreachable server used to burn one of the
  three update attempts on a download that never arrived, so three such hiccups made the agent give up on a version it
  had never actually fetched. A transient download failure is now retried without spending an attempt
  ([#418](https://github.com/fkauanGIT/StealthDesk/issues/418)).
- A personal access token no longer writes to the database on every request it authenticates. Its "last used" time is
  now refreshed at most once a minute, so a token driving a script or automation stops adding a write to every call
  ([#417](https://github.com/fkauanGIT/StealthDesk/issues/417)).
