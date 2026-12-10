# v1.4.0 — Signed updates and hardening

## Signed agent builds

Releases now sign the Windows agent with the project's own key, and the server serves the signature next to the
download. It is the groundwork for agents that update themselves.

## Updating agents

`StealthDesk.Agent.exe update` replaces an installed agent without an installer key. If the new agent isn't accepted by
the server within 2 minutes, the one that was there comes back.

## Security

This release closes five vulnerabilities. Upgrading is recommended for every deployment.

- A company administrator could reset the password of, or delete, a user more privileged than themselves — including a
  server administrator — and take over the account. Managing a user now requires being able to grant everything that
  user already holds. ([GHSA-qmq8-fq44-gv25](https://github.com/fkauanGIT/StealthDesk/security/advisories/GHSA-qmq8-fq44-gv25))
- Password-reset, confirmation and invite emails built their links from the request's `Host` header, so a forged header
  could send a victim's reset code to an attacker. Links now come from a trusted base URL. **Set `Email:PublicUrl` to
  your server's public address** (see the server settings reference).
  ([GHSA-8385-7588-mrfc](https://github.com/fkauanGIT/StealthDesk/security/advisories/GHSA-8385-7588-mrfc))
- A page from another origin on the same site could open the dashboard hub or the relay with the signed-in cookie and
  drive the terminal or remote control. Hub and relay connections are now refused unless they come from the server's own
  origin. ([GHSA-23hv-r644-86mx](https://github.com/fkauanGIT/StealthDesk/security/advisories/GHSA-23hv-r644-86mx))
- On Windows, a local user who created the agent's data folder before the service first ran stayed its owner and could
  redirect the agent that runs as SYSTEM. Protecting the folder now takes ownership of it.
  ([GHSA-9fvx-wm63-rrhq](https://github.com/fkauanGIT/StealthDesk/security/advisories/GHSA-9fvx-wm63-rrhq))
- On Windows, a local user could claim the desktop-client pipe during a service restart and pose as the agent to another
  session's desktop client. The agent now claims the pipe as its first instance.
  ([GHSA-hv2f-v99c-x8q5](https://github.com/fkauanGIT/StealthDesk/security/advisories/GHSA-hv2f-v99c-x8q5))
