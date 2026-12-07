---
module: Web account management
date: 2026-12-07
problem_type: design_pattern
component: testing_framework
severity: medium
audience: both
related_components:
  - authentication
  - ManageController
tags:
  - moq
  - usermanager
  - two-factor
  - controller-tests
  - negative-assertions
applies_when:
  - A controller test replaces a fake Identity store with a mocked UserManager<ApplicationUser>
  - A test must prove that rejected input, such as a wrong authenticator code, changes nothing on the account
---

# Close the mocked UserManager when a test must prove that nothing was written

## Context

The `ManageController` unit tests used to run against `RecordingUserStore`, a fake store that kept every saved field. A test with a wrong authenticator code could then read the saved flag, stamp and codes. That made it fail whatever write path the controller used.

PR #23 moved enabling the authenticator into `IdentityAuthenticatorEnrollment`. The controller tests now use a fake enrollment service and a Moq mock of `UserManager<ApplicationUser>`. A default Moq mock is loose: any call it was not set up for still succeeds and returns a default value. The first version of the replacement test only checked that the enrollment fake was not called. A later controller edit that called `SetTwoFactorEnabledAsync`, `ResetAuthenticatorKeyAsync` or `UpdateSecurityStampAsync` after a failed code check would still pass. That would turn on two-factor sign-in or rotate the key without proof of the code.

## Solution

In the rejected-input test, state the calls that are allowed, then forbid everything else:

```csharp
userManager.VerifySet(manager => manager.Logger = It.IsAny<ILogger>());
userManager.Verify(manager => manager.GetUserAsync(It.IsAny<ClaimsPrincipal>()));
userManager.Verify(manager => manager.VerifyTwoFactorTokenAsync(user, It.IsAny<string>(), It.IsAny<string>()));
userManager.Verify(manager => manager.GetAuthenticatorKeyAsync(user));
userManager.VerifyNoOtherCalls();
```

The `Logger` line is needed. The `UserManager` constructor sets `Logger` itself, so `VerifyNoOtherCalls` fails on it in every run until it is verified. Also check the loaded user object directly: its `TwoFactorEnabled` and `SecurityStamp` must still hold the values it was loaded with.

Check the saved-state outcomes, such as which codes the account holds, against the real Entity Framework store in the integration tests. Do not rebuild a recording store for them.

## Why it matters

A fake store catches writes by recording them, so a test against it sees any write the controller makes. A loose mock hides those writes, so the same assertions become weaker without any test going red. On the wrong-code path, a write that slips through is an authentication bypass: two-factor turns on, or the key changes, without the user proving the code. `VerifyNoOtherCalls` gives the mock the same "catch any write" property the fake store had.

## Evidence

- PR #23 rewrites `tests/UnitTests/Web/Controllers/ManageControllerTests/EnableAuthenticator.cs`. `InvalidTokenReturnsFormWithoutCallingEnrollment` replaces `InvalidTokenLeavesAccountUnchanged`. It verifies `GetUserAsync`, `VerifyTwoFactorTokenAsync`, `GetAuthenticatorKeyAsync` and the `Logger` setter, then calls `userManager.VerifyNoOtherCalls()`. It also asserts that the user keeps `TwoFactorEnabled == false` and `InitialSecurityStamp`.
- The test's own comment says the `UserManager` constructor sets `Logger`, so that call is expected.
- During review, the author's first run of the strengthened test failed on the unverified `Logger` setter. Verifying that setter made the test pass, 5 of 5.
- The saved-state checks moved to `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs`, which runs `IdentityAuthenticatorEnrollment` against the SQLite Entity Framework store.
