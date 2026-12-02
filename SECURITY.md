# Security policy

StealthDesk gives remote shell, desktop and file access to managed machines, so a vulnerability here can reach a
tenant's devices. Please report one privately, not in a public issue.

## Supported versions

Only the latest `1.x` release receives security fixes. Check the
[releases page](https://github.com/fkauanGIT/StealthDesk/releases) for the current one.

## Reporting a vulnerability

Use GitHub's private reporting: open the
[**Report a vulnerability**](https://github.com/fkauanGIT/StealthDesk/security/advisories/new) form (or the
**Security** tab of the repository, then **Report a vulnerability**). Only the maintainer can read it.

Please include, as far as you can:

- what the problem is and which part it affects (server, agent, desktop client, web client)
- the version or commit you tested
- where in the code it lives (file and line), if you looked
- steps to reproduce it, or a proof of concept
- what an attacker gains, and what they need first (an account, network access, a device on the tenant)
- a fix direction, if you have one

If you have several findings, one report per finding is easier to track, but a single report with all of them is
fine too.

## What to expect

- An acknowledgement within **7 days**.
- A first assessment (confirmed, needs more detail, or not a vulnerability) after that, with the reasoning.
- A fix released as a new version, and a [GitHub security advisory](https://github.com/fkauanGIT/StealthDesk/security/advisories)
  crediting you, unless you'd rather stay anonymous.
- A request to keep the details private until the fix is out. Once it is, you're free to write about it.

StealthDesk is maintained by one person and has no bug bounty, so there are no payments, but every report is read.

## Scope

In scope: the server, the agent, the desktop client, the web client and the Docker image published by this
repository.

Out of scope: a deployment that ignores the [deployment guide](docs/guides/deploying.md) (for example running
without HTTPS), and weaknesses in third-party software that StealthDesk only depends on. Report those to the
project that owns them.

StealthDesk hasn't had an independent security review yet; the [security model](docs/explanation/security.md)
describes what the code protects today.
