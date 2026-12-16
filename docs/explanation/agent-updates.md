# Agents updating themselves

An installed agent keeps itself on the same build as the rest of your fleet: it watches its server and, when the
server has a newer signed build, installs it. You keep the server up to date by hand; its agents follow.

## How it works

The agent checks its server when it starts and every six hours after that. Each check:

1. Reads the build's signature from the server at `/downloads/agent/windows/signature`. The signature names the
   version it belongs to (see [signing the agent's builds](agent-signing.md)).
2. Installs nothing unless that version is **higher** than the one the agent is running. An equal or older build is
   never installed, so a signed older build can't be served as if it were new.
3. Downloads the build from `/downloads/agent/windows` over HTTPS, into a folder only the system account and
   administrators can write.
4. Checks the signature against the public keys built into the agent. A build that isn't signed by one of those keys
   is not installed, whatever the server claims.
5. Installs the verified build the same way a hand-run `update` does: it swaps the files and brings the new agent up,
   and if the server doesn't accept the new agent within two minutes the previous one comes back.

Verifying and running happen from that protected folder, so nothing can swap the files between the check and the run.

If an update to a given version fails three times, the agent stops trying that version until the server offers a
different one — so a bad build can't send an agent into an endless update loop.

Only an installed agent updates itself.

## When an update fails

When an update fails, the agent sends the server its own signed message — the version it tried, why it didn't install,
and when — separate from the heartbeat, so the heartbeat report never changes shape and older servers keep accepting
it. The server keeps that failure on the device until a heartbeat reports the device running that version or a newer
one, so a device's page shows what went wrong and the device list can point out devices whose update failed or whose
agent is behind the build the server hands out.

Once an agent has given up on a version, someone with **Manage updates** permission can ask it to try again from the
device; that attempt runs at once and ignores the three-try limit for that one try. If there is nothing newer to
install the request simply does nothing. A build run from a console (`agent run`) and a debug build never replace
themselves, and nothing is downloaded on platforms where the agent doesn't install as a service.

## Turning it off

Set `AutomaticUpdates` to `false` in the agent's `Agent` settings:

```json
{
  "Agent": {
    "AutomaticUpdates": false
  }
}
```

With it off the agent checks nothing and downloads nothing; you then update agents yourself with `agent update`
(see the [agent command line](../reference/agent-command-line.md)). A server built from source that publishes no
signed build hands out no signature, so its agents never update themselves either.

## What controlling the server then allows

An agent runs with full control of its machine, and automatic updates let the server hand it a build to run. That is
safe only because the agent installs a build **just** when:

- its signature verifies against the public keys built into the agent — a key the server never holds, so taking over a
  server is not enough to make agents run your code (see [signing the agent's builds](agent-signing.md)); and
- its version is higher than the one installed, over HTTPS.

Whoever holds the signing key can publish a build every agent accepts. Keep that key safe. If you build StealthDesk
from your own source, you are your own publisher: sign with your own key, or turn automatic updates off.
