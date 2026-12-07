---
module: Infrastructure database mappings
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: high
audience: both
related_components:
  - database
  - testing_framework
tags:
  - ef-core
  - sql-server
  - migrations
  - nullability
applies_when:
  - A framework upgrade reports pending model changes but must preserve the existing SQL Server schema.
  - An owned object shares its table with its parent and has nullable columns.
---
# Fix EF model drift without changing the database contract

## Context

Entity Framework Core (EF Core) compares its current model with the model snapshot stored alongside the migrations. The .NET 10 upgrade exposed a mismatch: the model inferred required values where the existing catalog schema allowed nulls. A new migration that made those columns `NOT NULL` would change what the database accepts. For example, an item can be created without a description.

## Solution

If the existing schema is the intended contract, make the mapping match it. Keep the migration history and snapshot intact. In this repository, `Description` and `ShipToAddress.State` are optional. `ItemOrdered` is an optional owned object stored on the order item's row. Its `PictureUri` is optional, but `ProductName` stays required when the object exists. That distinction gives EF a value to check when deciding whether to reconstruct the object without requiring the whole object on every row.

Use `UseSqlServer()` and `Database.HasPendingModelChanges()` for both contexts to check the SQL Server model against its snapshot without opening a connection. That check does not read data. For changes to owned objects, also verify an order written by the old app against SQL Server. Reload it through the new app and compare the product IDs, names, and image values, including an item with no image. A fresh in-memory context rules out returning an object still tracked from the write, but does not replace the SQL Server check.

## Why it matters

Generating a migration would treat a change in model inference as a request to change stored data. Suppressing the warning would leave the mismatch in place. Fixing the mapping preserves the intended schema; the snapshot and stored-row checks answer different questions about that fix.

## Evidence

PR #3 adds the explicit optional mappings in `src/Infrastructure/Data/Config/CatalogItemConfiguration.cs`, `src/Infrastructure/Data/Config/OrderConfiguration.cs`, and `src/Infrastructure/Data/Config/OrderItemConfiguration.cs`. The last file retains `.IsRequired()` on `ProductName`. The PR adds no migration or snapshot edit. `tests/IntegrationTests/Data/PendingModelChangesTests.cs` checks both contexts with the SQL Server provider. `tests/IntegrationTests/Repositories/OrderRepositoryTests/ItemOrderedMaterialization.cs` reads through a second in-memory context. `tests/PublicApiIntegrationTests/CatalogItemEndpoints/CreateCatalogItemWithoutDescriptionTest.cs` expects `201 Created` and a null description when the request omits it.
