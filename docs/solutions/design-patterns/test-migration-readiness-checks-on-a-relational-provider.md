---
module: Database startup
date: 2026-12-07
problem_type: design_pattern
component: testing_framework
severity: medium
audience: both
related_components:
  - infrastructure
  - database
tags:
  - ef-core
  - sqlite
  - in-memory-provider
  - migrations
  - startup-readiness
applies_when:
  - Code calls GetPendingMigrationsAsync or other relational-only EF Core APIs behind an IsRelational() guard.
  - A readiness check treats a missing table as not ready yet.
---
# Test migration readiness checks on a relational provider

## Context

`DatabaseStartup` in wait mode serves only when neither context has pending migrations. `HasPendingMigrationsAsync` returns false when the provider is not relational, because the EF Core in-memory provider has no migrations. The first tests all used the in-memory provider. So they ran only the catalog-items check. A review found that removing the identity-migration check, or breaking the catch that treats a missing table as not ready, left every test green.

## Solution

Add cases that use SQLite with an open `DataSource=:memory:` connection. Do not run the SQL Server migrations under SQLite. Write the migration history with the provider's own scripts:

```csharp
var history = database.GetService<IHistoryRepository>();
await database.ExecuteSqlRawAsync(history.GetCreateScript());
foreach (var migrationId in database.GetMigrations())
{
    await database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(migrationId, "test")));
}
```

Create only the tables the check reads, with the minimum columns. Then drive each combination of migrated or pending and present or missing as an `InlineData` row. Leave one case with no table at all, so the catch path runs.

## Why it matters

The `IsRelational()` guard is needed for the in-memory tests. But it also makes them prove nothing about the migration checks. The migration checks are the part that stops a second host from serving before the first host has migrated.

## Evidence

- PR #11 adds `HasPendingMigrationsAsync` with its `IsRelational()` guard in `src/Infrastructure/Data/DatabaseStartup.cs`.
- `tests/IntegrationTests/Data/DatabaseStartupTests.cs` adds the `DatabaseStartupSqliteDatabases` fixture with `MarkAllMigrationsAppliedAsync` and the theory `WaitModeOnARelationalDatabaseServesOnlyOnceBothAreMigratedAndTheCatalogHasItems`. `tests/IntegrationTests/IntegrationTests.csproj` adds `Microsoft.EntityFrameworkCore.Sqlite`.
- The review record for this pull request shows two mutation checks. With the identity-migration clause removed, one case failed (1 failed, 11 passed). With the catch filter inverted, the no-table case threw and failed (1 failed, 11 passed).
