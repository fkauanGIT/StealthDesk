# v1.5.0 — Hardening

This release hardens the server, the deployment defaults and the Windows agent. It carries no new features; upgrading
is recommended for every deployment.

## Security

- The anonymous account endpoints (sign-up, password reset, invites and sign-in) are now rate limited per IP address
  and per email address, so they can't be used to send mail in bulk or to guess passwords across many accounts. Account
  lockout no longer lets anyone who knows an administrator's email keep that account locked out indefinitely.
- The Docker Compose deployment binds the server's port to the loopback interface by default, through a new
  `SERVER_BIND`. Docker writes its own firewall rules, so the port used to be reachable from the network even where the
  host firewall would block it — and on a fresh server the first account to register becomes the administrator. A proxy
  on the host still reaches the port; **set `SERVER_BIND=0.0.0.0` only if you mean to expose it directly** (see the
  deployment guide).
- The agent refuses a remote server address that isn't HTTPS, so its join key and traffic aren't sent in the clear.
- The web client now sends browser security headers — a Content-Security-Policy, `X-Content-Type-Options: nosniff`, and
  HSTS when it is reached over HTTPS — limiting what an injected script or a framing page could do.
- The server version endpoint now needs a signed-in caller, so the exact version isn't handed to anonymous scanners
  looking for unpatched servers.
- Release builds keep the agent signing key out of the build step, so a compromised build-time dependency can't read
  the key that signs every agent.

## Fixes

- Cancelling an agent update (Ctrl+C) now restores the agent that was running and clears the staged files, instead of
  leaving a half-swapped install behind.
