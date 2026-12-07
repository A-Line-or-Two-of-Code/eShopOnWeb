---
module: src/Web
date: 2026-12-07
problem_type: convention
component: infrastructure
severity: high
audience: both
related_components:
  - documentation
tags:
  - sql-server
  - tls
  - certificate-authority
  - docker
  - trust-server-certificate
applies_when:
  - The Web container connects to a SQL Server whose certificate comes from a private certificate authority
  - Documenting or reviewing the standalone docker run instructions in src/Web/Dockerfile
---

# Trust a private SQL Server certificate authority inside the Web image, then run that image

## Context

The Web app checks the SQL Server certificate when it opens the identity database connection. That check runs inside the Web container. The container has its own certificate store, so an authority the operator trusts on the host is unknown to it.

Outside Development, the app stops when it cannot prepare the identity database. A failed certificate check therefore stops the container before it creates the administrator.

## Solution

For a SQL Server with a private authority certificate, build a second image on top of `web`:

- `FROM web`, tagged `web-private-ca`.
- As root, copy the authority's PEM certificate into `/usr/local/share/ca-certificates/` under a `.crt` name and run `update-ca-certificates`.
- Switch back to `USER $APP_UID` so the app still runs as the non-root user.
- Run `web-private-ca` in place of `web` in the `docker run` command.

The last step matters as much as the others. A derived image that nothing runs changes nothing, and the container still stops.

Do not set `TrustServerCertificate=True` instead. It keeps encryption but skips the check that the app reached the right server. Keep it for a disposable local test server with throwaway data only.

## Why it matters

Without these steps an operator sees a failed connection and is tempted to turn the check off. With the check off, a server that pretends to be the database can receive the SQL login and the identity traffic. Trusting the authority in the image keeps the check on and makes the connection work.

## Evidence

- PR #33 changes the header comment of `src/Web/Dockerfile`. The comment says the check runs inside the Web container, so host trust is not enough. It gives the `web-private-ca` steps and says to run that tag in place of `web`.
- The same comment limits `TrustServerCertificate=True` to a disposable local test server and says never to use it for a server with real accounts.
- The first revision of those steps left the run command on `web`. A later review of PR #33 flagged it, and the comment now names the derived tag.
- Verification step, not run in PR #33: build `web`, build the derived image with a test authority, and confirm the connection succeeds with the check on.
