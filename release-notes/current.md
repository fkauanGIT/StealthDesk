# v1.6.4 — Steadier terminals and reinstalls

## Fixes

- A busy terminal session no longer grows the agent's memory without bound. When a shell produced output faster than
  the browser could receive it, the pending output piled up with no limit. The queue is now bounded, a slow consumer
  slows the producer instead of being outrun, and when the session closes the backlog is dropped right away
  ([#317](https://github.com/fkauanGIT/StealthDesk/issues/317)).
- Reinstalling an agent with a new `--server` address now sticks. After the server moved, a reinstall pointed at the
  new address would report success but the service kept connecting to the old one, and once the old name stopped
  resolving the device went offline. The address the device just joined is now saved, so the service keeps using it
  ([#318](https://github.com/fkauanGIT/StealthDesk/issues/318)).
