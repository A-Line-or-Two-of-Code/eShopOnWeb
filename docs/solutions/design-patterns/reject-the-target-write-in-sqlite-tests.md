---
module: Identity persistence
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: medium
audience: both
related_components:
  - authentication
  - testing_framework
tags:
  - sqlite
  - identity
  - rollback
  - fault-injection
applies_when:
  - An integration test must check how an Identity operation handles a database rejection other than a concurrency conflict.
---
# Make SQLite reject the write in a save-failure test

## Context

An authenticator reset changes the account row and the row that stores the authenticator key. A test that throws from `SavingChangesAsync`, before the database executes a statement, can check that the action reports the exception. It cannot show how the store handles a database rejection or whether the save can leave part of the change behind.

## Solution

Use a trigger in the test's SQLite database to reject the target write. Add it **after** seeding so setup can succeed. The reset test attaches `BEFORE INSERT` and `BEFORE UPDATE` triggers to `AspNetUserTokens` and uses `RAISE(ABORT, 'write rejected')`. It leaves writes to the account table alone, so an erroneous separate save of the two-factor flag can still succeed and fail the test.

Check both outcomes: the action reports the failure, and a fresh context reads the original flag, key, and security stamp. Keep the concurrency test separate: a stale account update and a rejected token statement take different paths through the store. If you need to prove that an earlier statement rolled back, also verify that it ran before the rejection. The final state alone does not establish statement order.

## Why it matters

A test can report the right error and read unchanged data simply because it stopped before storage was attempted. Rejecting the statement in SQLite exercises the real save path without adding failure switches to production code. It tests SQLite, not every database provider.

## Evidence

- PR #20 adds `RejectedResetWriteLeavesFlagKeyAndStampUnchanged` in `tests/IntegrationTests/Identity/ResetAuthenticatorEfStoreTests.cs`. It seeds the account before installing the triggers, checks that the action returns the reset view with invalid `ModelState`, and uses a fresh context to compare the stored flag, key, and stamp.
- `ApplicationUserStore` in `src/Infrastructure/Identity/ApplicationUserStore.cs` turns a rejected account update that is not a concurrency conflict into a failed result with the code `WriteRejected`. In `src/Web/Controllers/ManageController.cs`, that failed result leads to the reset error instead of the setup redirect. The reset tests build this store, so the triggers exercise that path.
