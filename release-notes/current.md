# v1.6.0 — Agent auto-update

Agents now keep themselves up to date from the server, and the server shows which ones couldn't.

## Features

- **Agents update themselves.** An agent checks the server for a newer signed build and installs it on its own, so
  keeping the server up to date keeps its agents up to date. Only a build signed by a trusted key is installed, and an
  agent that fails to install a version stops retrying it after three attempts. A build run from a console or a debug
  build never replaces itself. Turn it off with `AutomaticUpdates: false` in the agent's settings.
- **Failed and outdated updates are visible.** When an agent can't install an update, its device page shows the
  version it tried, why it failed and when, until the device runs that version or a newer one. The device list flags
  devices whose update failed or whose agent is behind the server's build, and a **Needs update** filter shows only
  them.
- **Ask an agent to try again.** A new **Manage updates** permission adds a *Try again* action on a device: it asks
  the agent to attempt the update at once, even after it has given up on that version.
