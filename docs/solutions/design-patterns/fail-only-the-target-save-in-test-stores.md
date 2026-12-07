---
module: Identity account management tests
date: 2026-12-07
problem_type: design_pattern
component: testing_framework
severity: medium
audience: both
related_components:
  - authentication
tags:
  - test-doubles
  - fault-injection
  - identity
  - user-store
  - atomic-save
applies_when:
  - A test store fakes a save failure to prove that an operation is all-or-nothing.
  - A test checks saved state after a failure, not only the response.
---
# Fail only the target save in a test store

## Context

The unit tests for `EnableAuthenticator` use `RecordingUserStore`. This fake Identity store records what a database would hold. They check that a failed setup leaves the saved two-factor flag and recovery codes as they were. The first version of its `FailSave` switch rejected every `UpdateAsync` call.

That hid a regression. Suppose the action saved the flag in a separate, earlier call and ignored that result. The earlier save would also be rejected. The saved flag would stay off, and the test would pass, even though a real store would have kept the flag.

## Solution

Make the injected failure fire only on the save the test is about. Let every other save succeed:

```csharp
// Only the save that carries recovery codes fails, so a separate earlier save of the
// flag would succeed and show up in the persisted state the tests assert on.
if (FailSave && _stagedRecoveryCodes != null)
```

The store should also commit staged changes only when `UpdateAsync` succeeds. Then the `Persisted*` members show what a real database would hold after the request.

## Why it matters

A switch that fails every write looks stricter, but it hides the defect a combined-save test exists to catch: a write that sneaks in before the combined save. When you narrow the failure, a stray earlier write succeeds and shows up in the saved state, and the test fails. This applies to any fake store used to prove that two writes happen in one save.

The `EnableAuthenticator` unit tests no longer use the fake store. Enabling the authenticator moved into `IdentityAuthenticatorEnrollment`, and those controller tests check only the form response. `RecordingUserStore` remains for the `ResetAuthenticator` tests, which use its `FailAuthenticatorKeySave` switch; no test sets `FailSave` now. The rule lives on in `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs`: `ConcurrentAccountEditInterceptor` and `ThrowOnceOnRecoveryCodeSaveInterceptor` fail only the save that carries recovery codes, through `StagesRecoveryCodes`, and the tests read what the real SQLite store kept. `EnrollmentSaveCountingInterceptor` checks that enrollment saves once.

A fake store still proves only how the controller behaves. Whether the real database rolls back is a separate question. Tests against each configured provider answer it, as `design-patterns/verify-identity-rollback-per-provider.md` describes.

## Evidence

- PR #9, `tests/UnitTests/Web/Controllers/ManageControllerTests/EnableAuthenticator.cs`: `RecordingUserStore.UpdateAsync` returns a failed result only when `FailSave` is set and `_stagedRecoveryCodes` is not null. Its comment explains that an earlier flag-only save must succeed so the tests catch it.
- In the same file, `FailedSaveKeepsTwoFactorOffAndOldCodes` and `FailedSaveKeepsTwoFactorOnAndLiveCodes` check `PersistedTwoFactorEnabled` and `PersistedRecoveryCodes` after the failure. They do not check only the returned view.
- PR #9's code review asked for this narrowing. The author recorded that the unit tests passed 57 of 57 with the narrowed switch.
