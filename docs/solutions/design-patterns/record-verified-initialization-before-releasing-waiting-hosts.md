---
module: Database startup
date: 2026-12-07
problem_type: design_pattern
component: infrastructure
severity: high
audience: both
related_components:
  - database
  - authentication
tags:
  - database-seeding
  - startup-readiness
  - database-restore
applies_when:
  - One host initializes a shared database and another waits before serving.
  - An operator can restore old data or remove sample records after setup.
---
# Record verified initialization before releasing waiting hosts

## Context

A readiness check must distinguish setup that never finished from setup that finished and was later cleaned up. In eShopOnWeb, an older seed could assign the administrator role even if demo-user creation failed. A restored database can therefore have the same visible state as a verified database after an operator removes the demo user: applied migrations, catalog items, and an administrator, but no demo user.

## Solution

Have the host that seeds verify the result and persist a completion record. Keep that record separate from checks for conditions that must still hold when a host starts. Here, Web verifies that the sample accounts exist and that the administrator has its role. PublicApi checks for the resulting record alongside its migration and catalog checks.

Test both histories. A restored administrator role without a record must not release the waiting host. A checked seed followed by deletion of the demo user must let the waiting host start without rerunning the seed. Match the lifetime of the record to the cleanup you intend to support. The record in this change is tied to the sample administrator, not the demo user.

## Why it matters

Checking the administrator role alone accepts an incomplete restore. Checking for the demo user on every start prevents an independent restart after an intentional cleanup. The completion record answers a different question: did the seeding host ever verify setup for these data?

## Evidence

- PR #11 adds `RecordSeedCompletedAsync` and `HasSeedCompletedRecordAsync` in `src/Infrastructure/Data/DatabaseStartup.cs`. The writer verifies the sample accounts and role before inserting `SampleSeedCompleted` on the administrator. The waiting path checks that record as well as the migration histories and catalog rows.
- `tests/IntegrationTests/Data/DatabaseStartupTests.cs` adds `WaitModeOnARestoredDatabaseWithOnlyAnInheritedAdministratorRoleWaits` and `WaitModeAfterACheckedSeedServesWhenTheDemoUserWasRemoved`. The first expects the restored fixture without a record to wait. The second runs the seeder, deletes the demo user, and expects the waiting host to serve.
