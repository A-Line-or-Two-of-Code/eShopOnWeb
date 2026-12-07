---
module: Identity persistence
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: high
audience: both
related_components:
  - authentication
  - database
  - testing_framework
tags:
  - ef-core
  - identity
  - in-memory-database
  - sqlite
  - concurrency
  - recovery-codes
applies_when:
  - An Identity operation saves account settings and dependent records together.
  - A write must preserve prior state in both relational storage and UseOnlyInMemoryDatabase mode.
---
# Verify Identity rollback on each configured provider

## Context

One save is not proof that a failed Identity operation leaves the account unchanged. In authenticator setup, the two-factor flag and security stamp belong to the account, but recovery codes have a separate record. Without the save guard, Entity Framework Core’s InMemory provider could insert that record before rejecting the account update because another request had changed it. The user saw a setup failure and received no codes, even though the store had changed.

SQLite with `DataSource=:memory:` still uses the SQLite provider. A rollback test on that connection does not exercise the provider selected by `UseOnlyInMemoryDatabase`.

## Solution

Test the conflict through the app’s actual provider registration. After setup stages the codes but before it saves, use a separate context to change the account’s `ConcurrencyStamp`, the value used to detect a stale account update. After setup reports failure, read the account through a third context. That read checks saved data rather than the objects left in memory by the failed request.

Cover both an account with no code record and one with existing codes. For the first, check that the failure did not create codes. For the second, check that an old code still redeems. The code count alone cannot distinguish the old set from a replacement set of the same size.

To prevent this conflict from writing any rows in InMemory mode, `InMemoryIdentitySaveGuard` compares the loaded stamp with the stored stamp before the save. A shared lock covers both the check and the save, so another save using the same guard cannot change the account between them. Share the guard across contexts that write to the same in-memory database. This handles stale account updates; it does not add general transaction rollback to the provider.

## Why it matters

A recording store that commits nothing on failure tests the controller’s response, not the database’s rollback behavior. A provider test that checks only the error response can miss the same partial write. Checking the saved state on each provider catches both a new code record left behind and old codes replaced without the user receiving new ones.

## Evidence

- PR #9 stages `TwoFactorEnabled` and `SecurityStamp` before `GenerateNewTwoFactorRecoveryCodesAsync` in `src/Web/Controllers/ManageController.cs`.
- PR #9 registers the same guard instance for the in-memory Identity contexts created by `src/Infrastructure/Dependencies.cs`. In `src/Infrastructure/Identity/InMemoryIdentitySaveGuard.cs`, the guard acquires the save lock and throws `DbUpdateConcurrencyException` on a stamp mismatch before the provider writes.
- PR #9 adds `FailedAuthenticatorSaveDoesNotInsertRecoveryCodes` and `FailedAuthenticatorSaveKeepsExistingRecoveryCodes` in `tests/IntegrationTests/Identity/EnableAuthenticatorInMemoryStoreTests.cs`. They use the app’s in-memory registration and read through a fresh context. The second test also redeems an old code. `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs` checks the conflict separately with SQLite.
