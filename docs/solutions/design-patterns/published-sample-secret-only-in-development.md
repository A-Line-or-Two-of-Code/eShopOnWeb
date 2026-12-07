---
module: Infrastructure identity
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: high
audience: both
related_components:
  - infrastructure
tags:
  - jwt
  - signing-key
  - configuration
  - environments
applies_when:
  - A secret has a sample value committed in source, such as AuthorizationConstants.JWT_SECRET_KEY
  - Adding a fallback value for a setting that only matters in deployed environments
---
# Allow a published sample secret only in the exact Development environment

## Context

`AuthorizationConstants.JWT_SECRET_KEY` is in the source, so anyone can sign an administrator token with it. Before PR #3, PublicApi validated tokens with that key in every environment. The fix keeps the sample for local runs and tests without letting a deployed host trust it.

## Solution

Resolve the key once at startup in a pure function, `JwtSigningKey.Resolve(configuredKey, environmentName)`, and apply these rules in order:

- No key configured: return the sample only when the environment is exactly `Development`. Throw otherwise, naming `Authentication:JwtSigningKey`.
- Key equal to the sample: throw. Someone copying the public value into configuration would bring the hole back.
- Read the key as UTF-8, so no character is lost, and throw if it is shorter than 32 bytes (HMAC-SHA256 needs 256 bits).

Do not widen the fallback to names like `Docker`. The compose override sets `ASPNETCORE_ENVIRONMENT=Docker` and publishes the ports, so that name says nothing about who can reach the host. Compose instead requires the value with `${ESHOP_JWT_SIGNING_KEY:?...}` and passes the same value to both hosts.

Register the result as a singleton in each host, and pass it to both the issuer (`IdentityTokenClaimService`) and the validator (`IssuerSigningKey`). Each host then has one source for the key.

## Why it matters

A length check alone accepts the public sample, because the sample is long enough. An environment-name fallback for anything other than `Development` leaves a reachable stack open to forged administrator tokens. When a deployment switches keys, old tokens stop working at once. Switch Web and PublicApi together, and do not keep the old key for compatibility.

## Evidence

PR #3 adds `src/Infrastructure/Identity/JwtSigningKey.cs` with these rules and calls it from `src/Web/Program.cs` and `src/PublicApi/Program.cs`. `tests/UnitTests/Infrastructure/Identity/JwtSigningKeyResolve.cs` covers the sample key rejected in Production, a missing key rejected in `Docker` and Production, a 31-byte key rejected, exact UTF-8 bytes for a non-ASCII key, and the sample returned only in Development. `docker-compose.override.yml` requires `ESHOP_JWT_SIGNING_KEY` for both services. `README.md` documents the shared key and the switch-over.
