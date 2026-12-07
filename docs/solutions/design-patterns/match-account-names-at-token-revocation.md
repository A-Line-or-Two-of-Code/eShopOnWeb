---
module: Sample account session revocation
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
  - jwt
  - session-revocation
  - username-matching
applies_when:
  - Token issuance follows a user-name lookup that can match a different spelling
  - A validator decides which accounts need revocation checks before reading the database
---

# Match account identity on both sides of token revocation

## Context

eShopOnWeb checks the current security stamp, a value that changes when access is revoked, for the deployed sample accounts. It skips that database lookup for other names. The name comparison therefore decides whether the revocation check runs at all. The text accepted by the account lookup and the text recognized by the validator must agree for the accounts being retired.

## Solution

Issue new tokens with the name returned by the account lookup, not the caller's spelling. Treat already-issued tokens as a separate input: changing the issuer cannot rewrite those claims. The sample-name check handles case differences and trailing ordinary spaces before deciding whether to read the stored stamp.

For a future provider or comparison rule, test equivalent spellings against the actual account lookup as well as the revocation helper. The unit test for trailing spaces checks the application rule; it does not exercise SQL Server or cover every database comparison rule.

## Why it matters

A validator can correctly reject a stale stamp for the exact stored name and still skip the check for another spelling. An upgrade test using only newly issued tokens cannot check whether claims written by the old issuer still reach revocation.

## Evidence

- PR #13 changes `src/Infrastructure/Identity/IdentityTokenClaimService.cs` from writing the requested `userName` to using `user.UserName ?? userName` for the name claim.
- `src/Infrastructure/Identity/SampleAccountSessions.cs` calls `SampleAccounts.IsReservedIn` before reading the stored account. `src/Infrastructure/Identity/SampleAccounts.cs` uses `TrimEnd(' ')` and `StringComparison.OrdinalIgnoreCase` for that classification.
- `tests/UnitTests/Infrastructure/Identity/SampleAccountsRules.cs` checks uppercase and trailing-space forms of the sample administrator name in `Production`. Those tests call the classification helper directly.
