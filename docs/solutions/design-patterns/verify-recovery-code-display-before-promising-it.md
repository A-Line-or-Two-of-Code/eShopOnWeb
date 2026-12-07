---
module: Authenticator setup
date: 2026-12-07
problem_type: design_pattern
component: authentication
severity: medium
audience: both
related_components:
  - frontend
tags:
  - authenticator-reset
  - recovery-codes
  - razor-views
applies_when:
  - The authenticator reset or setup page tells users when they will get replacement recovery codes.
---
# Verify that users can see replacement recovery codes

## Context

The authenticator reset warning said that resetting the key also reset the recovery codes. Removing that claim corrected the warning without changing what the reset does. Moving the promise to the app verification step would require a separate check: saving replacement codes does not show them to the user.

## Solution

Before promising replacement codes, follow the redirect from `EnableAuthenticator` to `ShowRecoveryCodes`. Check which Razor view `View(model)` selects and verify that the rendered page shows the new codes. In particular, check the exact filename: `ShowRecoverCodes.cshtml` and `ShowRecoveryCodes.cshtml` are different names.

If the change only corrects the reset warning, remove the inaccurate clause. Keep the instructions to verify the app and the warning about losing access if setup is not complete.

## Why it matters

A save can replace the old codes even if the confirmation page fails to render. In that case, the user cannot rely on the old codes and has not seen the new ones. Checking the rendered page tests the outcome the warning would promise.

## Evidence

PR #34 changes `src/Web/Views/Manage/ResetAuthenticator.cshtml:13` to read “This process disables 2FA until you verify your authenticator app.” The diff removes the recovery-code clause, keeps the access-loss warning, and does not change the confirmation page.
