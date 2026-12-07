---
module: Identity account management
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: high
audience: both
related_components:
  - data_model
tags:
  - identity
  - usermanager
  - security-stamp
  - two-factor
  - recovery-codes
  - atomic-save
applies_when:
  - A controller action must store two or more Identity account changes together or not at all.
  - Code replaces a UserManager setter, such as SetTwoFactorEnabledAsync, with a direct property assignment.
---
# Combine Identity changes into one save by staging fields, rotating the stamp, and undoing on failure

## Context

Before this change, `EnableAuthenticator` in `ManageController` called `SetTwoFactorEnabledAsync(user, true)` and then `GenerateNewTwoFactorRecoveryCodesAsync`. Each call made its own save. If the second save failed, two-factor stayed on and the account had no recovery codes. A user who then lost the authenticator device could be locked out.

The obvious fix is to change the order of the two calls. That still leaves two saves, so a failure between them still leaves the account half-changed.

## Solution

Make one UserManager call do the only save, and stage everything else on the loaded user before that call:

```csharp
var wasTwoFactorEnabled = user.TwoFactorEnabled;
var previousSecurityStamp = user.SecurityStamp;
user.TwoFactorEnabled = true;
user.SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecurityStampByteLength));
var recoveryCodes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
if (recoveryCodes == null)
{
    user.TwoFactorEnabled = wasTwoFactorEnabled;
    user.SecurityStamp = previousSecurityStamp;
    // log, add a ModelState error, reload the key, return the view
}
```

Three points are easy to miss:

1. **Rotate the security stamp yourself.** The security stamp is the value Identity compares to decide whether other sessions are still valid. The setter you replaced also rotated it. A plain `user.TwoFactorEnabled = true` does not. Without a new stamp, other sessions keep working after two-factor turns on. The action stages a new 20-byte random stamp so it is saved with the flag and the codes.
2. **Undo the staged values when the save fails.** The user object stays tracked for the rest of the request. Any later save would store the staged flag and stamp. Restoring the old values stops that.
3. **Report a failed result as a retry, not an exception.** A failed save now shows the setup page with an error and the same authenticator key. The user can submit a new code.

The snippet above is the version PR #9 put in the controller. PR #23 moved the staging, the single save and the cleanup into `IdentityAuthenticatorEnrollment` in `src/Infrastructure/Identity/IdentityAuthenticatorEnrollment.cs`. The controller now only builds the form response from its `Enabled` or `SaveFailed` result. Restoring the flag and stamp alone does not stop a later save from writing the staged recovery codes. The service also restores `ConcurrencyStamp` and the recovery-code row's tracking, as `design-patterns/restore-pre-operation-tracking-after-failed-identity-save.md` describes.

A single save is all-or-nothing only when the configured store makes it so. A relational database does. The in-memory provider needs the separate guard that `design-patterns/verify-identity-rollback-per-provider.md` describes.

## Why it matters

Using the UserManager setter for each change is the natural pattern, but every setter is its own save. When you replace a setter with a direct assignment, you also take on the side effects the setter used to handle. The stamp rotation is the security-sensitive one. If you drop it, nothing fails visibly, and stale sessions stay valid.

## Evidence

- PR #9, `src/Web/Controllers/ManageController.cs`: removes the `SetTwoFactorEnabledAsync(user, true)` call. It stages `TwoFactorEnabled` and a new `SecurityStamp` before `GenerateNewTwoFactorRecoveryCodesAsync`, and restores both when the result is null. Its comment says the change prevents a failure that would "enable two-factor while other sessions keep their old stamp". The constant `SecurityStampByteLength = 20` carries the comment "Matches the 20 random bytes Identity uses for its own security stamps."
- PR #9, `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs`: `SuccessfulSetupSavesFlagAndTheCodesShownToTheUser` checks that the saved stamp changed. `ConflictingSaveLeavesFlagStampAndCodesUnchanged` checks that the flag, the stamp and the codes are all unchanged after a conflicting save. Both tests read the account back through a fresh SQLite context.
- PR #9, `tests/UnitTests/Web/Controllers/ManageControllerTests/EnableAuthenticator.cs`: `RetryAfterFailedSaveEnablesTwoFactorWithShownCodes` showed that a fresh request after a failed save completes setup with the same authenticator key. PR #23 moved that check to `EnrollmentRetryAfterConflictSavesTheCodesItReturns` in `tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs`.
