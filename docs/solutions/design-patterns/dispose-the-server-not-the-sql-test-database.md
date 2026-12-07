---
module: SQL Server upgrade checks
date: 2026-12-07
problem_type: design_pattern
component: database
severity: high
audience: both
related_components:
  - testing_framework
tags:
  - sql-server
  - test-fixtures
  - data-loss
  - resource-lifetime
applies_when:
  - A test creates or migrates a SQL Server database.
  - A test runner takes a SQL Server connection string from its caller.
---
# Remove the test server instead of deleting a database by name

## Context

Run database upgrade tests on a disposable SQL Server instance. A random database name avoids most collisions, but it does not prove that the database at that name still belongs to the run.

An ownership file with a database identifier helps reject a mismatch. It does not bind a later `DROP DATABASE` to the database that passed the check. If another session replaces the database between the two statements, deletion still targets the name. Putting those statements in one batch removes a client round trip, not the gap between the check and the deletion. An ownership file also cannot help if setup fails before the writer saves it.

## Solution

Give each run a disposable server and let the environment that starts it remove it. Keep the writer responsible for creating and populating the test database. If creation fails, stop before applying migrations. Keep the runner responsible for its local files, not for issuing SQL to delete databases.

This uses an entire server instance rather than one database on a shared instance. Choose that cost when the test already has a disposable service available. For a local run, supply a disposable instance and remove it yourself afterward. The script does not manage a caller-supplied instance.

## Why it matters

On a shared server, a cleanup error can delete someone else's data. On an isolated server, cleanup does not need to reconnect to SQL Server or read a separate ownership file. The same disposal policy covers a passing run and a setup failure before the writer saves any order details.

## Evidence

PR #10 configures a dedicated SQL Server service in `.github/workflows/dotnetcore.yml`. `tests/UpgradeChecks/StoredOrderWriter.Net6/Program.cs` accepts only `write` and calls `CreateAsync()` before `MigrateAsync()`. `tests/UpgradeChecks/run-stored-order-check.sh` asks for a disposable server and its exit trap removes only the temporary work directory. `tests/UpgradeChecks/run-stored-order-check.test.sh` asserts that the runner invokes only `write` when the writer refuses a name, fails, or completes successfully.
