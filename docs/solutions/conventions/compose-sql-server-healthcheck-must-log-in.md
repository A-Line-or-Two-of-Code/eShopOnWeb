---
module: Docker Compose
date: 2026-12-07
problem_type: convention
component: infrastructure
severity: medium
audience: both
related_components:
  - database
tags:
  - docker-compose
  - healthcheck
  - sql-server
  - arm64
  - startup-order
applies_when:
  - A Compose service must not start until SQL Server accepts logins.
  - Someone changes the sqlserver image, its health check or the apps' depends_on.
---
# Gate Compose apps on a SQL Server health check that really logs in

## Context

The old `docker-compose.yml` used `depends_on: - "sqlserver"`. That form only orders container start. Web and the Public API could connect before SQL Server accepted logins, so a first `docker compose up` could log a seeding failure.

## Solution

- Give each app a long-form dependency, `sqlserver: condition: service_healthy`.
- Make the health check run a real query. Do not check only the port, because SQL Server opens the port before logins succeed. The check runs `/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -Q "SELECT 1" -b`. `-C` trusts the self-signed certificate, and `-b` makes a SQL error fail the check.
- Pass the password through `SQLCMDPASSWORD="$$MSSQL_SA_PASSWORD"`, not `-P`. With `-P`, the password is in the process's command-line arguments while the check runs. `$$` keeps Compose from expanding the variable itself.
- Use an image that ships `sqlcmd`. This change moved to `mcr.microsoft.com/mssql/server:2022-latest`. The comment in the Compose file says `azure-sql-edge` has no client tools on arm64 and is retired. A login check on that image would never pass there, and it would block both apps.
- The new image is published for amd64 only, so set `platform: linux/amd64`. arm64 hosts then need amd64 emulation.
- Keep the health check and every `depends_on` in `docker-compose.yml`, not in the override file, so the base file alone keeps the order.

## Why it matters

Each of these looks fine on the machine where it was written. A port check passes too early. A check on an image without `sqlcmd` never passes. A missing platform line or an argument password causes problems only on other hosts. CI never starts the stack, so a test that parses the Compose files is the only automatic guard.

## Evidence

- PR #11 changes `docker-compose.yml`: it adds the `healthcheck` block with its comments, `platform: linux/amd64`, and `condition: service_healthy` on both apps.
- `tests/UnitTests/Compose/ComposeStartupOrderTests.cs` parses both Compose files with YamlDotNet. It asserts the `sqlcmd` path, `-C`, `-U sa`, `-Q "SELECT 1"`, `-b`, the `SQLCMDPASSWORD` form, and that `-P` is absent. It also asserts that the override defines no `depends_on` or `healthcheck`.
- Not verified by this pull request: a live `docker compose up`, and a run on an arm64 host. The SQL Server image could not be pulled where the change was built.
