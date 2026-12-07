---
module: Docker configuration
date: 2026-12-07
problem_type: convention
component: database
severity: medium
audience: both
related_components:
  - infrastructure
tags:
  - sqlclient
  - ef-core
  - docker-compose
  - tls
applies_when:
  - Upgrading Microsoft.EntityFrameworkCore.SqlServer from 6.x
  - Connecting to the Compose sqlserver container
---
# Compose SQL connections need TrustServerCertificate after the EF Core upgrade

## Context

PR #3 moves `Microsoft.EntityFrameworkCore.SqlServer` from 6.0.8 to 10.0.15. The pull request states that the newer SQL client encrypts connections by default and validates the server certificate. The `sqlserver` container in Compose presents a self-signed certificate, so the connection fails validation.

## Solution

Add `TrustServerCertificate=True;` only to the Docker connection strings in `src/Web/appsettings.Docker.json` and `src/PublicApi/appsettings.Docker.json`. Leave other connection strings alone, so deployments with a real certificate still validate it. After the change, check a catalog read and a sign-in against the running stack. A port check is not enough.

## Why it matters

The two seeding steps fail differently. Outside `Development`, which includes the Compose `Docker` environment, a host stops when it cannot prepare the identity database, so a failed TLS handshake there shows as a stopped container. A catalog seeding failure is only logged in every environment, and the host keeps listening. A stack that answers on 5106 and 5200 can therefore still fail every catalog request, and in `Development` every sign-in request as well. The LocalDB strings in the default `appsettings.json` files were not changed or checked on Linux, so treat them as unverified on Windows.

## Evidence

PR #3 appends `TrustServerCertificate=True;` to `CatalogConnection` and `IdentityConnection` in `src/Web/appsettings.Docker.json` and `src/PublicApi/appsettings.Docker.json`, and bumps the SQL Server provider in `src/Infrastructure/Infrastructure.csproj`. The reason, that the new client encrypts by default and the container's certificate is self-signed, is stated in the PR #3 description and was not tested against a running container: pulling the SQL Server image was refused. The LocalDB check was deferred in review for the same reason.
