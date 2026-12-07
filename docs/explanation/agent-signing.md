# Signing the agent's builds

Releases sign the agent, and the server serves the signature at `/downloads/agent/windows/signature`. Nothing checks
it on a machine yet: that comes with [automatic updates](https://github.com/fkauanGIT/StealthDesk/issues/367).

An agent runs with full control of its machine. Before it can [update itself](https://github.com/fkauanGIT/StealthDesk/issues/367),
it needs a way to tell a build made by whoever publishes StealthDesk from any other file a server hands it.

## Why a hash isn't enough

The SHA-256 on the **Add device** page comes from the same server as the file. It catches a file damaged on the way,
but whoever replaces the file on the server replaces the hash too. A signature is made with a private key the server
never has.

## Who does what

| Who | Does | Holds |
|---|---|---|
| The publisher (whoever releases StealthDesk) | signs each release | the private key |
| Someone running a server | updates the server | no key |
| Each agent | installs an update only if its signature verifies | the public key, built in |

Customers never receive the private key: with it they could publish builds every agent accepts. The public key is safe
for anyone to read. Someone who builds StealthDesk from their own source is their own publisher: they use their own
key, or turn automatic updates off.

## The options

| Option | What it gives | What it costs |
|---|---|---|
| **The project's own key** (chosen) | agents refuse updates the publisher didn't sign | free; Windows still shows an unknown publisher |
| **A commercial code-signing certificate** | Windows shows the publisher's name; fewer antivirus and SmartScreen warnings, though a new publisher may still see some | paid, renewed periodically, after an identity check |
| **A cloud signing service or key vault** | the private key never leaves the service, and each use is recorded | paid; more setup |

These add up rather than replace each other. A certificate bought later signs the Windows executables, while the
project's own signature keeps protecting updates.

Certificate authorities require the private key of a code-signing certificate to stay on certified hardware, so a
commercial certificate usually can't be copied into a GitHub secret as a file. Plan on a hardware token or a cloud
service, and compare current prices and eligibility when the time comes.

## What gets signed

The signature covers the agent's zip **and its version**, with ECDSA P-256 and SHA-256, which .NET has built in.
Signing the version matters: an old genuine build stays genuine, and without the version a server could push one with
a known flaw back onto its agents. An agent updates to a newer version only.

The consequence: going back to an older server doesn't take the agents back. To downgrade an agent, run its install
command on the machine.

## Where the private key lives

In a GitHub Actions secret of an [environment](https://docs.github.com/actions/deployment/targets-for-deployment/using-environments-for-deployment)
limited to version tags, read only by the job that publishes a release.

- A public repository doesn't make secrets public: they're encrypted, and workflows run for pull requests from forks
  don't receive them.
- Anyone who can write to the repository can change a workflow to use or leak a secret. Limit who can write, and who
  can create version tags.
- GitHub never shows a secret again. Without a copy elsewhere, such as a password manager, it can't be recovered or
  moved. **Make that copy before anyone else depends on your releases.**

## Creating the key

Once, by the publisher, from the repository's root, with the [GitHub CLI](https://cli.github.com) signed in:

1. Create the `release` environment in the repository's settings, and allow it to be used by `v*` tags and `main`
   (for publishing a tag again by hand).
2. Run the script. It stores the private key straight in the `AGENT_SIGNING_KEY` secret, without writing it to disk,
   and puts the public key in `StealthDesk.Agent.Core/Updates/Keys/`:

    ```bash
    dotnet run .github/scripts/agent-signing.cs -- new-key
    ```

3. Commit that public key. A release fails if the secret and the committed keys don't match.

The script keeps no copy of the private key, so it can't be backed up afterwards. To have a copy, make the key with
another tool, save it in a password manager, and set the secret and the public key from it.

## Replacing the key

An agent accepts up to two public keys, so a key can be replaced while the old one still works:

1. Add the new public key to the agent, and release it **signed with the old key**.
2. Wait until the agents have updated. One that was off the whole time still knows only the old key.
3. Sign releases with the new key.
4. In a later release, remove the old public key.

## If something goes wrong

| What happened | What to do |
|---|---|
| **The key leaked** | Replace it at once with the steps above, and tell whoever runs a server. Until an agent has the new list, whoever has the old key and controls its server can push a build to it. |
| **The key was lost** | No new release can be accepted by installed agents. Make a new key and reinstall each agent from its install command. |
| **An update is refused** | The agent keeps running as it was. Check that the release was signed and that the server serves the signature with the zip. |

## Mistakes to avoid

- Committing the private key, or printing it in a workflow's log. A key that was ever public has to be replaced, even
  after the commit is removed.
- Creating the key on a shared machine, or leaving the file behind after storing it.
- Signing builds of pull requests or branches: only a version tag is signed.
- Signing a build other than the one published. The signature has to be of the exact zip the server in the image
  serves.
- Replacing the key and releasing only with the new one: agents that never saw it stop updating.

## What signing doesn't protect against

Whoever controls a server already controls its devices through the [remote terminal](../guides/terminal.md). Signing
stops that server from installing a build of its own through updates; it doesn't limit what the server's own features
can do. See the [security model](security.md).

## Before selling the product

- Who keeps the private key, and who takes over if that person can't.
- A backup copy outside GitHub, and a practised key replacement.
- Whether to add a commercial certificate, for the publisher's name in Windows.
- Whether the key should move to a signing service that records each use.
