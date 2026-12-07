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
  - security-stamp
  - cookies
  - jwt
  - session-revocation
applies_when:
  - Code relies on a security stamp change to end existing sessions or tokens
  - A security stamp or a value derived from it is put into an API token
---

# A security stamp change ends nothing unless something compares it

## Context

ASP.NET Core Identity changes a user's security stamp, a random value stored on the account, when the password is removed or the stamp is updated. Its default cookie validator then signs out sessions that carry the old stamp. This app does not run that validator: `ConfigureCookieSettings` installs `RevokeAuthenticationEvents`, whose `ValidatePrincipal` only checked an in-memory revocation cache. Public API tokens were checked only against the signing key and last seven days. So removing the published sample password left every earlier cookie and token working.

## Solution

Compare the stamp yourself, on both hosts:

- **Web cookies.** `RevokeAuthenticationEvents.ValidatePrincipal` now calls `SampleAccountSessions.IsCookieRefusedAsync`, which reads Identity's own stamp claim (`ClaimsIdentityOptions().SecurityStampClaimType`) and compares it with the stored stamp. The cookie is encrypted, so the raw stamp is safe there.
- **API tokens.** `IdentityTokenClaimService` adds the claim `eshop_security_stamp_hash`, a SHA-256 hash of the stamp, and PublicApi's `JwtBearerEvents.OnTokenValidated` refuses a mismatch. Do not put the raw stamp in a token: anyone holding a JWT can read its claims, and Identity derives email and phone confirmation codes from the raw stamp.
- A missing claim counts as not current, so tokens issued before the claim existed are refused.

The check runs only for the sample user names outside Development. Full stamp validation for every user was not used, because ordinary stamp changes such as a phone number update would sign users out.

If a future change revokes access by changing a stamp, first find where the stamp is compared. If nothing compares it, the change revokes nothing.

## Why it matters

A test that only checks the stamp changed passes while every old session still works. Only a test that presents an old cookie or token to the running host shows the revocation.

## Evidence

- PR #13 changes `src/Web/Configuration/RevokeAuthenticationEvents.cs` to call `SampleAccountSessions.IsCookieRefusedAsync` after its cache check.
- PR #13 adds `src/Infrastructure/Identity/SampleAccountSessions.cs`, whose comments give the reason for hashing the token stamp, and adds the hash claim in `src/Infrastructure/Identity/IdentityTokenClaimService.cs`.
- `src/PublicApi/Program.cs` adds `OnTokenValidated`, which calls `context.Fail` when `IsTokenRefusedAsync` is true.
- Tests: `RejectsSampleAdminSessionWithStaleStampInProduction` in `tests/UnitTests/Web/Configuration/RevokeAuthenticationEventsValidatePrincipal.cs`, `SampleAdminTokenIssuedBeforeStampChangeIsUnauthorized` in `tests/PublicApiIntegrationTests/AuthEndpoints/SampleAccountTokenOutsideDevelopmentTest.cs`, and `WebTokenCarriesTheHashOfTheStoredStampAndNotTheStampItself` in `tests/FunctionalTests/Web/WebIssuedTokenSecurityStampTest.cs`.
