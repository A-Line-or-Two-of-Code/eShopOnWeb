---
module: Test infrastructure
date: 2026-12-07
problem_type: convention
component: testing_framework
severity: medium
audience: both
related_components:
  - data_model
tags:
  - sqlite
  - ef-core
  - hilo-sequences
  - test-fixtures
applies_when:
  - A test needs real transactions, foreign keys or several connections on CatalogContext
  - No SQL Server is available where the tests run
---
# Run the SQL Server catalog model on a SQLite file in tests

## Context

The EF in-memory provider runs no transactions and enforces no foreign keys. Tests of atomic or concurrent writes need a relational database. CI has no database service, and SQLite runs inside `dotnet test` with no credentials. A SQLite file, not an in-memory SQLite connection, lets each simulated request open its own connection on the same data.

The catalog model keeps SQL Server hi-lo sequences for its keys. SQLite has no sequences, so `EnsureCreated` fails on the model as it is.

## Solution

- Remove every sequence from the model for the SQLite context only. The integration fixture overrides `OnModelCreating` in a `CatalogContext` subclass. The functional fixture replaces `IModelCustomizer` with a `RelationalModelCustomizer` subclass. Both call `RemoveSequence` for each entry in `GetSequences()`, so SQLite generates those keys itself. The production model does not change.
- Build the schema with `EnsureCreated`. The migrations are SQL Server specific.
- Put the file under `Path.GetTempPath()` with a new GUID in its name, so test classes do not share data.
- Release connections before deleting the file. A pooled connection keeps the file open. The functional fixture uses `Pooling=False` in its connection string. The integration fixture calls `SqliteConnection.ClearAllPools()` in `Dispose` before `File.Delete`.

Know the gap: SQLite takes a write lock at transaction start, so it runs competing transactions one after another. SQL Server lets them overlap. A SQLite test of a race proves the outcome on SQLite, not SQL Server's lock order.

## Why it matters

Without these steps, the model fails to build on SQLite, or test runs leave temp files behind. A test author may then fall back to the in-memory provider, where transaction and rollback tests pass without testing anything.

## Evidence

- PR #12 adds `tests/IntegrationTests/Checkout/SqliteCheckoutDatabase.cs`, with `SqliteCatalogContext` removing sequences and `Dispose` calling `SqliteConnection.ClearAllPools()` before `File.Delete`.
- `tests/FunctionalTests/Web/WebTestFixture.cs` uses `Pooling=False`, `EnsureCreated`, and `SqliteCatalogModelCustomizer` replacing `IModelCustomizer`, and deletes the file in `DisposeAsync`.
- `tests/FunctionalTests/FunctionalTests.csproj` adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15.
