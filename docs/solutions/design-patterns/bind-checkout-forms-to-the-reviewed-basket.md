---
module: Web checkout
date: 2026-12-07
problem_type: design_pattern
component: frontend
severity: high
audience: both
related_components:
  - service_layer
  - testing_framework
tags:
  - checkout
  - form-replay
  - antiforgery
applies_when:
  - A Razor Pages form acts on a record that the server resolves again when the form is posted
  - Completing one request lets the same user start a new record of the same kind
---
# Bind the form to the basket the buyer reviewed

## Context

A checkout retry must stay tied to the basket the buyer reviewed. Suppose the buyer orders basket A, adds an item to basket B, then submits the old form from another tab. A transaction protects the writes for the basket it receives. It does not stop the page from handing it B instead of A.

An optional `BasketId` does not solve this if omitting it means “order the current basket.” But keeping a form without a separate `BasketId` field does not require that fallback. The form already submits a protected request verification token from the rendered page.

## Solution

For this Razor Pages checkout, put the reviewed basket ID in the request verification token through `IAntiforgeryAdditionalDataProvider`. Record it before rendering the form. On POST, compare the ID recovered from the token with the current basket loaded for the signed-in buyer. Use the token for comparison, not to select the basket. If the token names no basket or a different one, return the buyer to the basket page before invoking checkout.

Keep the basket comparison in checkout. The provider is registered for the web app, so a token without basket data is normal on other pages. This binds a form to a basket ID, not to a version of its lines.

## Why it matters

Test the retry through the page, not just through a service call with a fixed basket ID. Submit the rendered token, complete the order, create a new basket, then repost the original token without a separate basket field. Check both the saved order count and the new basket. Also post with a token from another page so a missing ID cannot silently reopen the fallback.

## Evidence

- PR #12 adds `src/Web/Pages/Basket/CheckoutBasketTokenData.cs` and registers it in `src/Web/Configuration/ConfigureWebServices.cs`. The provider returns empty additional data when no basket was set for the response.
- `src/Web/Pages/Basket/Checkout.cshtml.cs` sets the ID on render and compares the posted token’s ID against `BasketModel.Id` before calling `CheckoutAsync`.
- `tests/FunctionalTests/Web/Pages/Basket/CheckoutConflictTest.cs` checks a successful first submission without a separate basket field, then checks that replay leaves the order count and the new basket item alone. A separate test submits a home page token and checks that checkout places no order.
