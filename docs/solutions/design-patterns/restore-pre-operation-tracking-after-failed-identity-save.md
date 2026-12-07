---
module: Identity persistence
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: high
audience: both
related_components:
  - authentication
  - testing_framework
tags:
  - identity
  - ef-core
  - change-tracking
  - recovery-codes
  - rollback
applies_when:
  - An Identity operation fails after staging changes and the caller needs to save again through the same Entity Framework context.
---

# Restore pending edits to their state before the Identity operation

## Context

A database rollback does not clear the changes that Entity Framework still holds in memory. In authenticator enrollment, a later save through the same context can write replacement recovery codes that the user never received. Resetting the whole account to its original database values avoids that leak but loses edits the caller had already staged.

## Solution

If the request can end without another write, dispose of the context rather than adding custom cleanup. If the context must remain writable, undo only what the failed operation staged. For enrollment, that means the account row and the recovery-code row identified by user ID, login provider, and token name. Leave other token rows alone.

Before the operation, capture the affected tracked entries' current values, original values, state, and modified properties. The original values are the store's comparison baseline; they are not necessarily the values the caller had when the operation began. On failure, restore the snapshot and detach entries that the operation began tracking. Include the account's `ConcurrencyStamp`: the user store changes it as part of the attempted save even though enrollment does not explicitly set it.

Test cleanup with an error that rejects the first save without changing the stored `ConcurrencyStamp`. Stage an unrelated edit before enrollment. After the error, save through the same context and read through a fresh one. Check that the earlier edit reached the database but the enrollment changes did not. Run the failure case both with and without existing recovery codes so the test covers updating a row as well as adding one.

## Why it matters

A fresh read immediately after failure establishes what the first save left in the database, not what a later save can write. A second save that fails on a stale stamp also does not prove cleanup. A later save that actually persists an earlier edit distinguishes selective cleanup from either leaving the failed changes pending or discarding all pending work.

## Evidence

- PR #23 adds `TrackedEntrySnapshot` and `RestoreTracking` in `src/Infrastructure/Identity/IdentityAuthenticatorEnrollment.cs`. The service captures state before staging enrollment and restores it on failure. Its token filter matches the account, provider, and recovery-code token name.
- In `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs`, `EnrollmentErrorKeepsEditsStagedBeforeEnrollment` checks that a later save persists a phone-number edit and an unrelated token, but not the new flag, stamp, or codes. `EnrollmentErrorWithExistingCodesLeavesTheLiveCodesForALaterSave` checks that the later save writes nothing and every original code still redeems.
