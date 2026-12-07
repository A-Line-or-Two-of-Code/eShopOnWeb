---
module: Identity seeding and sample accounts
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: high
audience: both
related_components:
  - infrastructure
  - api_layer
  - frontend
tags:
  - identity
  - sample-accounts
  - published-credentials
  - fail-closed
  - upgrade
applies_when:
  - A user name and password that anyone can read in the repository must stop working on deployed hosts
  - A startup seed is being limited to one environment
---

# Retire a published credential on every path, not only in the seed

## Context

The sample accounts `demouser@microsoft.com` and `admin@microsoft.com` use `AuthorizationConstants.DEFAULT_PASSWORD`, which is published in this repository. Making `AppIdentityDbContextSeed.SeedAsync` create them only in `Development` stops new databases from getting them. It does not stop the published login from working on a deployed host, because four other paths can still bring it back.

## Solution

Close each path where it starts:

- **Rows from earlier versions.** Outside Development the seed checks each stored sample account with `CheckPasswordAsync(user, DEFAULT_PASSWORD)` and calls `RemovePasswordAsync` when it still matches. It also removes `admin@microsoft.com` from Administrators, because anyone could have changed that password while it was public.
- **Public registration.** `SampleUserNameValidator` refuses to create a sample user name outside Development, while updates to the stored row still pass so the seed can disable it.
- **Change-password page.** `SampleAccountPasswordValidator` refuses `DEFAULT_PASSWORD` for a sample account outside Development, so a retained account cannot be set back to it.
- **Sessions and tokens issued before the change.** These are refused by comparing the security stamp (see the companion learning on stamp checks).

Register the validators after `AddIdentity`, which adds its default validators only when none is registered yet. Use one rule for where sample secrets are allowed (`SampleSecrets.AreAllowedIn`, an exact ordinal match on `Development`) in every place: seed, validators, cookie and token checks, and the login page hint.

Finally, run the identity seed in its own `try` with `catch (Exception ex) when (SampleSecrets.AreAllowedIn(...))`. If the disable step fails outside Development, the host must stop, not log the error and serve sign-in with the old password still stored.

## Why it matters

Each missed path reopens the credential the whole change exists to close. A deployed host that logs a failed seed and keeps listening is the worst case: it looks healthy while `admin@microsoft.com` still accepts the published password. The catalog seed keeps its log-and-continue behaviour, so a host can still answer while catalog reads fail.

## Evidence

- PR #13 adds `DisableSampleCredentialsAsync` and `RevokeSampleAdministratorAsync` in `src/Infrastructure/Identity/AppIdentityDbContextSeed.cs`.
- PR #13 adds `src/Infrastructure/Identity/SampleUserNameValidator.cs` and `src/Infrastructure/Identity/SampleAccountPasswordValidator.cs`, registered in `src/Web/Program.cs` and `src/PublicApi/Program.cs` after `AddIdentity`.
- Both `Program.cs` files split the identity seed into its own `try` whose `catch` has the `when (SampleSecrets.AreAllowedIn(app.Environment.EnvironmentName))` filter.
- Tests in this change: `ProductionSeedDisablesSampleCredentialsStoredByDevelopmentSeed` and `ChangingASampleAccountBackToThePublishedPasswordFailsOutsideDevelopment` in `tests/IntegrationTests/Identity/AppIdentityDbContextSeedTests.cs`, `RegisteringTheSampleAdminWithTheSamplePasswordCreatesNoUserAndCannotSignIn` in `tests/FunctionalTests/Web/SampleAccountsOutsideDevelopmentTest.cs`, and `UpgradedHostRefusesThePublishedPasswordAndTheEarlierSampleAdminToken` in `tests/PublicApiIntegrationTests/AuthEndpoints/SampleAdministratorUpgradeTest.cs`.
