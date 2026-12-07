---
module: Web and PublicApi authentication
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: medium
audience: both
related_components:
  - api_layer
  - testing_framework
tags:
  - jwt
  - signing-key
  - integration-tests
applies_when:
  - A token issuer and its consumer load signing settings in separate hosts.
  - The test setup cannot start both application hosts in one process.
---
# Verify the Web token issuer and PublicApi validator independently

## Context

Web signs the tokens that the admin page sends to PublicApi. A test that signs in through PublicApi and sends the token back to PublicApi checks role enforcement on that host. It does not show that Web reads the same signing setting. A test that creates its own token and sends it to PublicApi has the same gap on the Web side.

## Solution

Keep the same-host sign-in test, but pin each host to a non-sample value in its own test. In the Web test, configure `Authentication:JwtSigningKey`, resolve the registered `ITokenClaimsService`, and check that the token carries the administrator role when validated with the configured key. Check that it fails validation with the sample key. In the PublicApi test, use the same test value, send a token signed with it to `POST api/catalog-items`, and expect `201 Created`. Send a token signed with the sample key and expect `401 Unauthorized`.

These tests verify each host against a known value, not just against its own configuration. They do not exercise the browser or pass an actual Web response to the running API. To check that full path, start the two hosts in separate processes and use the token obtained through Web against PublicApi.

## Why it matters

The hosts can both start and pass their own sign-in checks even if they read different keys. A shared expected value catches either host ignoring the setting. The negative cases make sure the old sample key does not still work when a private key is configured.

## Evidence

PR #3 documents the shared setting in `README.md` and resolves it in `src/Web/Program.cs` and `src/PublicApi/Program.cs`. `tests/FunctionalTests/Web/WebIssuedTokenWithConfiguredKeyTest.cs` calls Web's registered token service and tries both keys. `tests/PublicApiIntegrationTests/AuthEndpoints/ConfiguredSigningKeyTest.cs` exercises PublicApi with both keys. `tests/PublicApiIntegrationTests/AuthEndpoints/IssuedTokenRoundTripTest.cs` covers sign-in and role enforcement within PublicApi.
