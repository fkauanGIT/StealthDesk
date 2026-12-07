# Releasing a version

Each release publishes the server image on Docker Hub, tagged with its version (`0.5.0`), its minor version (`0.5`)
and `latest`, and a GitHub release with the Windows agent (`StealthDesk.Agent.zip`, with its desktop client), its SHA-256 and its [signature](../explanation/agent-signing.md). A pre-release
such as `0.5.0-rc.1` gets only its own tag, and `latest` stays where it was.

## Choosing the version number

StealthDesk follows [Semantic Versioning](https://semver.org): `MAJOR.MINOR.PATCH`. What decides which number to
bump is never "how much changed" or "how many issues it closes" — it's what the release does to whoever is
already running the version before it:

- **PATCH** (`1.3.0` → `1.3.1`): only fixes, nothing a user of the server or the agent has to do differently and
  nothing new to learn. A release that closes bug issues and adds no feature is a patch release, even if it
  closes many of them at once.
- **MINOR** (`1.3.0` → `1.4.0`): adds something new (a permission, an endpoint, a page) without breaking what was
  there before. Existing deployments upgrade the same way as any other release and keep working exactly as they
  did.
- **MAJOR** (`1.x.0` → `2.0.0`): breaks something that used to work without the user changing anything on their
  end — an older agent the server now refuses, an endpoint removed or reshaped, a migration that doesn't carry old
  data forward on its own. StealthDesk hasn't shipped one of these yet.

A release that mixes fixes and features is still a minor release: the feature is what decides, since it's the
larger promise to keep. Only a release with fixes and nothing else is a patch.

`v1.0.0` is the one exception: three bug fixes and nothing else, which by this rule should have been a patch of
`v0.8.0`. It was given a major version instead because it marked something else entirely — the point the project
called itself stable — not a signal about compatibility. That was a one-time, deliberate call, not a precedent:
a bug-fix-only release from here on is a patch.

## What the Release workflow does

The [Release workflow](https://github.com/fkauanGIT/StealthDesk/blob/main/.github/workflows/release.yml) runs on version tags:

1. It checks that the tag matches `<Version>` in `Directory.Build.props` and the heading of
   [`release-notes/current.md`](https://github.com/fkauanGIT/StealthDesk/blob/main/release-notes/current.md), such as `# v0.5.0 — Deployment`, which becomes the
   release's title.
2. It builds the image once and runs the deployment tests on it, behind an HTTPS proxy. Nothing is published unless
   they pass.
3. It creates the release as a draft with the agent taken out of that image, signed, adds the signature to the image and
   pushes it, then makes the release public.
4. It opens a pull request that keeps the notes as `release-notes/v0.5.0.md` and starts `current.md` for the next
   version.

## Cutting a release

Write its notes in `release-notes/current.md` as changes land, set the version, merge, then tag `main` with an
annotated tag and push it (`git tag -a v0.5.0 -m "v0.5.0" && git push origin v0.5.0`). If a step after the tests
fails, run the workflow again by hand with the tag.

Pushing to Docker Hub takes a repository secret, `DOCKERHUB_TOKEN`: an access token of the `franciscokauan` account
with read and write access.

Signing the agent takes the `AGENT_SIGNING_KEY` secret of the `release` environment: see
[creating the key](../explanation/agent-signing.md#creating-the-key).
