---
module: Checkout persistence
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: high
audience: both
related_components:
  - service_layer
  - frontend
tags:
  - ef-core
  - transactions
  - in-memory-provider
  - checkout
applies_when:
  - A service promises that several saves commit together or not at all
  - The app can be configured to run on the EF Core in-memory provider (UseOnlyInMemoryDatabase)
---
# Refuse transactional work up front on a database that cannot run transactions

## Context

Checkout saves quantities, inserts an order and deletes the basket. These must commit together. If the basket delete fails after the order insert, the buyer keeps a basket that can be ordered again.

The app has a `UseOnlyInMemoryDatabase` switch that selects the EF Core in-memory provider. That provider cannot run a transaction. An early design let the unit of work run the checkout without a transaction in that mode and log a warning. Each save then committed on its own, so the partial failure stayed possible in a mode the app supports.

## Solution

In `EfUnitOfWork.ExecuteInTransactionAsync`, check `_context.Database.IsRelational()` before anything else. When it is false, log a warning and throw `TransactionsNotSupportedException`. The work never runs, so nothing is written.

Then handle the refusal where the user is:

- `CheckoutModel.OnPost` catches `TransactionsNotSupportedException`, adds `CheckoutUnavailableMessage` to the model state and returns the page. The buyer sees "Checkout is not available" instead of an error page.
- Checks that do not need a write move before the call. The empty-basket check now runs in `OnPost` before `CheckoutAsync`, so an empty basket still redirects to the basket page in in-memory mode.
- Tests that need checkout to succeed move to a provider that supports transactions. The functional `TestApplication` now uses a temporary SQLite file.

Also, do not wrap a user transaction in an execution strategy. The checkout work is not safe to replay, and EF refuses a user transaction when a retrying strategy is configured.

## Why it matters

A "best effort" fallback breaks the promise the interface makes, and the code that calls it cannot tell. Refusing before the first write keeps the promise in every mode. Moving write-free checks ahead of the refusal keeps behaviour that does not depend on the transaction.

## Evidence

- PR #12 adds `src/Infrastructure/Data/EfUnitOfWork.cs`. It throws `TransactionsNotSupportedException` when `IsRelational()` is false, before `BeginTransactionAsync`, and its comment says why no execution strategy wraps the transaction.
- `src/Web/Pages/Basket/Checkout.cshtml.cs` checks for an empty basket before `CheckoutAsync` and catches `TransactionsNotSupportedException` to show `CheckoutUnavailableMessage`.
- `tests/IntegrationTests/Checkout/CheckoutFailureRecoveryTests.cs` test `InMemoryCheckoutDoesNotKeepAnOrderWhenBasketDeleteFails` uses the app's `UseOnlyInMemoryDatabase` registration with a failing basket delete. It asserts the refusal, no order, and the basket quantity still at `1`.
- `tests/FunctionalTests/Web/Pages/Basket/CheckoutInMemoryTest.cs` covers the empty-basket redirect and the "not available" page in in-memory mode.
- `README.md` documents that checkout is refused in in-memory mode.
