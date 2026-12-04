# v1.3.2 — Safer agent updates

## Fixes

- Updating an agent no longer removes the working one when the update fails: the previous agent keeps running. This
  holds when updating to this version or a later one, so the warning in v1.3.1's notes no longer applies.
