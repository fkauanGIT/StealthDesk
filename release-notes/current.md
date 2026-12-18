# v1.6.1 — Agent report compatibility

## Fixes

- The server now verifies and reads an agent's report from the exact bytes the agent signed, instead of rebuilding
  the message first. A later server that adds a field to a signed message no longer breaks reports from agents built
  before that field existed, so upgrading the server keeps working with the agents already in the field
  ([#326](https://github.com/fkauanGIT/StealthDesk/issues/326)). Existing 1.6.0 agents need no change, and a report
  whose signed bytes don't match is still refused.
