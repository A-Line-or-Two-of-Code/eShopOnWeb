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

Web only logs a seeding failure and keeps listening. Under Compose, the Public API does not seed: it waits for Web's seed and exits if the seed never completes. So a stack that answers on 5106 can still fail every catalog and sign-in request. Check a catalog read and a sign-in on 5106, a catalog read on 5200, and that the Public API container is still running. The LocalDB strings in the default `appsettings.json` files were not changed or checked on Linux, so treat them as unverified on Windows.

## Evidence

PR #3 appends `TrustServerCertificate=True;` to `CatalogConnection` and `IdentityConnection` in `src/Web/appsettings.Docker.json` and `src/PublicApi/appsettings.Docker.json`, and bumps the SQL Server provider in `src/Infrastructure/Infrastructure.csproj`. The reason, that the new client encrypts by default and the container's certificate is self-signed, is stated in the PR #3 description and was not tested against a running container: pulling the SQL Server image was refused. The LocalDB check was deferred in review for the same reason.
