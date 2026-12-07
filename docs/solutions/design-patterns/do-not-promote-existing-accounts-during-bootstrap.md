---
module: Administrator provisioning
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: high
audience: both
related_components:
  - infrastructure
  - api_layer
tags:
  - identity
  - administrator-provisioning
  - role-changes
  - sessions
applies_when:
  - Startup can assign a privileged role to an account selected by email
  - A signed-in browser can obtain an API token with roles read from the database
---

# Do not promote an existing account during administrator setup

## Context

Checking the configured password proves that it matches the stored account. It does not establish who holds sessions already open for that account. This matters in eShopOnWeb because the token issuer reads the account's current roles. An old browser session need not carry an administrator role itself to receive a new token that does.

## Solution

Treat `Identity:Administrator:Email` as the name of an account to create, not an account to promote. If the name is unused, create the account with its role. If it already belongs to an administrator, leave the account and password alone. If it belongs to any other user, stop and ask the operator to use an unused address, even when the configured password matches.

If a later feature needs to promote an existing account, make it a separate operation. Check what a session opened before promotion can do after it, including whether it can obtain a token with the new role without a fresh sign-in.

## Why it matters

A test that checks only the stored role or configured password does not check who can use the new privilege. Refusing to promote an existing shopper also keeps a provisioning retry from treating an unrelated account as part of the setup.

## Evidence

- PR #13 adds the existing-account guard in `src/Infrastructure/Identity/AppIdentityDbContextSeed.cs`. `ProvisionAdministratorAsync` leaves an existing administrator alone and rejects an existing non-administrator without using the password to justify promotion.
- `src/Infrastructure/Identity/IdentityTokenClaimService.cs` reads the user's current roles with `GetRolesAsync` and puts those roles in the token it issues.
- `tests/IntegrationTests/Identity/AppIdentityDbContextSeedTests.cs` adds `ProvisioningRefusesToPromoteAnExistingUserEvenWhenItsPasswordMatches`. It checks that the seed throws and the existing account does not gain the role.
