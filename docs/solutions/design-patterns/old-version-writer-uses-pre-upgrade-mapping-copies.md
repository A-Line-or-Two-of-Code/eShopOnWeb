---
module: SQL Server upgrade checks
date: 2026-12-07
problem_type: design_pattern
component: database
severity: high
audience: both
related_components:
  - testing_framework
  - data_model
tags:
  - ef-core
  - upgrade-check
  - owned-types
  - net6
  - linked-sources
applies_when:
  - A test must save data the way a previous framework or EF Core version did, then read it with the current one.
  - The upgrade changed EF Core mapping configuration without changing the database schema.
---
# Write old-version test data through the old mapping, not the current one

## Context

An upgrade check needs rows that the old app would have written. The easy route is a small program on the old framework that links the current entity, context, migration and mapping sources. That route is wrong when the upgrade changed mapping files.

The .NET 10 upgrade made the owned `ItemOrdered` navigation optional and marked several properties `.IsRequired(false)`. The schema and `CatalogContextModelSnapshot.cs` did not change. So the model comparison passes, yet the current mapping still runs on the writer's save path. A writer that links it saves through the upgraded rules, and the check then reads new-code output with new code. It proves nothing about orders already in production.

## Solution

Build the old-version writer as its own project, outside `eShopOnWeb.sln`, so the solution build never compiles an end-of-life target or old packages.

- Link the shared sources: entities, `CatalogContext.cs`, migrations, and `Data/Config/*.cs`.
- Exclude each mapping file the upgrade changed, and add a pre-upgrade copy of it beside the project. Each copy is the current file minus the settings the upgrade added, with a comment saying which settings were removed.
- Check each copy against the unchanged model snapshot, which still records the pre-upgrade model. Where repository history holds the original files, compare against those too; the snapshot alone cannot show a removed setting that had no schema effect.
- Add package references the linked files need, because linking a source file does not bring its project's package references. Here that is `Ardalis.GuardClauses`, which `CatalogItemOrdered` calls.
- Pin the old provider version the app shipped with, and patch any vulnerable transitive package it pulls in.

## Why it matters

Without the copies, the check passes even when the upgraded mapping fails to build `ItemOrdered` from rows the old app stored. That failure shows up only on real customer orders. The copies are the one place that defines what "written by .NET 6" means. A setting left in or dropped by mistake changes what the check tests, so review them as carefully as product code.

## Evidence

PR #10 adds `tests/UpgradeChecks/StoredOrderWriter.Net6/StoredOrderWriter.Net6.csproj`. It targets `net6.0` with `Microsoft.EntityFrameworkCore.SqlServer` 6.0.8. It links `src/Infrastructure/Data/Config/*.cs` but excludes `CatalogItemConfiguration.cs`, `OrderConfiguration.cs` and `OrderItemConfiguration.cs`, and it references `Ardalis.GuardClauses` 4.0.1 and `Microsoft.Data.SqlClient` 2.1.7 directly. Its comment says the project is not part of `eShopOnWeb.sln`. The replacements live in `tests/UpgradeChecks/StoredOrderWriter.Net6/PreUpgradeConfig/`. The `OrderItemConfiguration.cs` copy maps `ItemOrdered` with `OwnsOne` and a required `ProductName`, and its header comment says it omits the optional `PictureUri` and optional `ItemOrdered` navigation settings the upgrade added. The reader, `tests/IntegrationTests/UpgradeChecks/StoredOrderUpgradeCheck.cs`, notes that the optional mapping lets EF Core leave `ItemOrdered` null.
