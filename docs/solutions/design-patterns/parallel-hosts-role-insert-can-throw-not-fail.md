---
module: Identity seeding
date: 2026-12-07
problem_type: design_pattern
component: infrastructure
severity: medium
audience: both
related_components:
  - authentication
  - database
tags:
  - identity
  - concurrency
  - seeding
  - dbupdateexception
  - entity-framework
applies_when:
  - Web and PublicApi seed the same identity database at startup
  - Seed code treats a lost insert race as a failed IdentityResult
---

# A lost role insert race can throw, not return a failed result

## Context

Web and PublicApi both run `AppIdentityDbContextSeed.SeedAsync` at startup against one identity database. Both can find the Administrators role missing and both try to insert it. The database allows one row per role name. A guard that re-checks only when `RoleManager.CreateAsync` returns a failed `IdentityResult` misses the case where the losing insert throws `DbUpdateException` from the unique index. Outside Development an identity seed failure now stops the host, so the loser crashes even though the role exists.

## Solution

In `EnsureAdministratorsRoleAsync`:

1. Return early if `RoleExistsAsync` is already true.
2. Wrap `CreateAsync` in `catch (DbUpdateException)`.
3. In the catch, set the refused role entity to `EntityState.Detached`. The context still tracks the failed insert, and a later `SaveChangesAsync` would try it again.
4. Re-check `RoleExistsAsync`. Return if the other host created the role; rethrow otherwise.
5. Handle a failed `IdentityResult` the same way: fail only if the role still does not exist.

Apply the same pattern to other writes both hosts make at startup. In this change, `RevokeSampleAdministratorAsync` catches `DbUpdateConcurrencyException`, clears the change tracker, and fails only if the stored user is still an administrator.

## Why it matters

The in-memory provider used by the tests has no unique index, so ordinary tests never see the exception. The race shows up only on SQL Server, typically on a first `docker-compose up`. The test in this change reproduces it with a save interceptor that stores the role from another context and then throws. It does not run against SQL Server.

## Evidence

- PR #13 adds `EnsureAdministratorsRoleAsync` with the `DbUpdateException` catch, the detach and the re-check in `src/Infrastructure/Identity/AppIdentityDbContextSeed.cs`.
- `tests/IntegrationTests/Identity/AppIdentityDbContextSeedTests.cs` adds `SeedSucceedsWhenTheOtherHostStoresTheAdministratorsRoleFirst` and `SeedThrowsWhenTheAdministratorsRoleInsertFailsAndNoOtherHostStoredIt`, both using `SeedTestFailingSaveInterceptor`, and `ConcurrentSampleAdministratorRevocation` for the revocation race.
