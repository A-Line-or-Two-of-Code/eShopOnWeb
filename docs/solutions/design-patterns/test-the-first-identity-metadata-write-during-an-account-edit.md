---
module: Identity persistence
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: medium
audience: both
related_components:
  - infrastructure
  - testing_framework
tags:
  - identity
  - concurrency
  - startup-readiness
applies_when:
  - Startup adds a user token as metadata for an existing ASP.NET Core Identity account.
  - The write should leave an account already loaded for editing valid.
---
# Test the first Identity metadata write during an account edit

## Context

The Compose seeder records completion as an Identity user token on the sample administrator. In this Entity Framework Core store, `UserManager.SetAuthenticationTokenAsync` also updates the administrator row. That changes its concurrency stamp, the value the store checks to detect competing updates. A password change that already loaded the account can fail even though the startup write did not change its password.

## Solution

For this internal completion record, keep the save off the administrator row. `RecordSeedCompletedAsync` adds the token directly to `AppIdentityDbContext.UserTokens` and skips writing when a completion record already exists. The default seeding mode does not record completion. This guidance is for startup metadata, not for credentials or security settings that need Identity's account updates.

To test the boundary, first seed the account without writing the record. Load the account for a password change in a separate context. Then run the startup mode that makes the first record and finish the password change. Use a relational store and check that the password change succeeds. Starting with the record already present exercises the early return, not the save under test.

## Why it matters

The important case is an existing account with no completion record. It occurs when an initialized database first starts in the mode that records completion. Tests that start with an empty database or check only subsequent restarts miss that transition.

## Evidence

- PR #11 adds the direct token insert and the existing-record guard in `src/Infrastructure/Data/DatabaseStartup.cs`. The comment at the insert explains why saving through `UserManager` would change the administrator's concurrency stamp.
- In `tests/IntegrationTests/Data/DatabaseStartupTests.cs`, `SeedingAgainKeepsAnAdministratorPasswordChangeInProgressValid` uses SQLite. It first seeds without a record, loads the administrator, runs startup again in a separate scope, and asserts that the password change succeeds. `SeedModeWritesNoCompletionRecord` checks that the default mode leaves the token table empty.
