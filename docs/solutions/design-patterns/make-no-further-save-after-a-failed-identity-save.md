---
module: Identity persistence
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: medium
audience: both
related_components:
  - data_model
tags:
  - identity
  - usermanager
  - authenticator-key
  - failure-path
  - user-token
applies_when:
  - A controller action calls a UserManager method that stages a user token, such as ResetAuthenticatorKeyAsync, and handles its failure.
  - Someone adds a save, retry or extra UserManager write to an existing Identity failure branch.
---
# Make no further save in a request after an Identity save fails

## Context

`UserManager.ResetAuthenticatorKeyAsync` stages the new authenticator key as a user token, rotates the security stamp, and makes one save. When that save fails, the account row and the key are not stored. The new key is still pending in the store for the rest of the request. `UserManager` has no call that withdraws it.

So any later save in the same request can store the new key. That can happen even though the user was just told the reset failed. Examples are a retry, a second `UpdateAsync`, or a call such as `SetTwoFactorEnabledAsync` that saves on its own.

## Solution

On the failure branch of an Identity write that staged a token:

- Put back the plain fields you changed on the loaded user, such as `TwoFactorEnabled` and `SecurityStamp`. The object in memory then matches what is stored.
- Do not call any `UserManager` method that saves, and do not save the context.
- Return a view or redirect that writes nothing. The request's context is disposed when the request ends, and that discards the pending token.

State this rule in a comment on the failure branch. Nothing else enforces it. `ManageController.ResetAuthenticator` does this:

```csharp
if (!saved)
{
    // The new key stays pending in the store and cannot be withdrawn through UserManager, so this
    // path must make no further save in the request; the request scope discards the pending key.
    user.TwoFactorEnabled = wasTwoFactorEnabled;
    user.SecurityStamp = previousSecurityStamp;
    ...
    return View(nameof(ResetAuthenticator));
}
```

If a failure must lead to another write, do it in a new request. The user retrying the reset is one example. The new request has a fresh context.

## Why it matters

The bug this prevents is silent. The user sees "could not be reset" while the database holds a new key that their authenticator app does not have. Restoring only the fields on the loaded user does not remove the pending token. A reviewer who sees the fields put back can assume the account is fully reverted.

## Evidence

- PR #20, `src/Web/Controllers/ManageController.cs`: the failure branch of `ResetAuthenticator` puts back `TwoFactorEnabled` and `SecurityStamp`. Its comment says the new key stays pending and cannot be withdrawn through `UserManager`, so the branch makes no further save. It returns the reset view.
- PR #20, `tests/UnitTests/Web/Controllers/ManageControllerTests/ResetAuthenticator.cs`: `FailedKeySaveRestoresFlagAndStampOnLoadedUser` checks that the loaded user holds the original flag and stamp after a failed save. `RetryAfterFailedKeySaveResetsTheAuthenticator` makes the retry with a new controller, which models a new request.
- PR #20, `tests/IntegrationTests/Identity/ResetAuthenticatorInMemoryStoreTests.cs`: `ConflictingResetSaveDoesNotInsertAKey` reads the account through a fresh scope after a failed reset and finds no key stored.
