---
module: Catalog seeding
date: 2026-12-07
problem_type: design_pattern
component: infrastructure
severity: medium
audience: both
related_components:
  - database
tags:
  - ef-core
  - retry
  - change-tracker
  - database-seeding
applies_when:
  - A seed or import method retries SaveChanges on the same DbContext after a failure.
  - The method receives a DbContext from a caller that may already track its own changes.
---
# A seed retry must detach only the entities its failed attempt added

## Context

The old `CatalogContextSeed.SeedAsync` retried by calling itself with the same `CatalogContext`. When a save failed, the brands it had added stayed in the change tracker as `Added`. The database was still empty, so the `AnyAsync` guard passed again, and the next attempt added a second batch. The next successful save could then write both batches. The old code also ran `throw;` after a successful recursive retry, so a recovered failure still reached the caller as an error.

## Solution

Use a bounded loop. Collect every entity that one attempt adds, and on failure set only those to `EntityState.Detached` before the next attempt:

```csharp
catch (Exception ex) when (attempt < maxRetries)
{
    foreach (var entity in seededEntities)
    {
        catalogContext.Entry(entity).State = EntityState.Detached;
    }
    logger.LogWarning(ex, "Seeding the catalog failed on attempt {Attempt} of {MaxAttempts}; retrying in {RetryDelay}.", ...);
    await Task.Delay(retryDelay);
}
```

Return as soon as an attempt succeeds. Rethrow only from the last attempt, which the exception filter allows by letting it pass. Wait between attempts, because retries with no delay all fail on the same short outage.

Do not use `ChangeTracker.Clear()`. A review of this change found that it detaches changes the caller is tracking, so a pending edit the caller added before seeding is never saved.

## Why it matters

The `AnyAsync` guard on each table looks like it makes a retry safe, but it only checks the database. The duplicate rows come from the tracker. Clearing the whole tracker swaps the duplicate rows for lost caller changes, which is harder to notice.

## Evidence

- PR #11 rewrites `src/Infrastructure/Data/CatalogContextSeed.cs`. `AddAndSaveAsync` records each batch in `seededEntities`, and the catch block detaches only those entities. The comment above the detach loop says why.
- `tests/IntegrationTests/Data/CatalogContextSeedTests.cs` adds `SeedAsyncRecoversFromATransientSaveFailureWithoutDuplicatingRows`. It uses a `SaveChangesInterceptor` that fails the first save, then asserts exactly 5 brands, 4 types and 12 items. `SeedAsyncKeepsTheCallersPendingChanges` asserts that a brand the caller adds before seeding is still saved afterwards.
- `SeedAsyncThrowsAfterTheLastAttemptFails` asserts that the seeder throws after `maxRetries + 1` failed attempts.
