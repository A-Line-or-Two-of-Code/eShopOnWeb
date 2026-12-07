---
module: Checkout persistence
date: 2026-12-07
problem_type: design_pattern
component: data_model
severity: high
audience: both
related_components:
  - service_layer
  - testing_framework
tags:
  - ef-core
  - change-tracking
  - checkout
  - concurrency
applies_when:
  - A request previews an aggregate and later writes it using the same Entity Framework Core context
  - Another context can commit a change between the preview and the write
---
# Read fresh basket lines after taking the checkout lock

## Context

The checkout page reads the basket before checkout begins. Entity Framework Core tracks the basket and its lines in the request’s context. If another context then commits an increase from one unit to four, starting a transaction does not discard the tracked quantity of one. Checkout can build the order from the stale line and then delete the basket with the newer quantity.

## Solution

Treat freshness and locking as separate checks. At the checkout boundary, `EfUnitOfWork` calls `ChangeTracker.Clear()` to discard entities loaded before the transaction. Inside the transaction, `CheckoutService` loads and writes the basket row before reading its lines through `SetQuantities`. Clearing tracking removes the old values; taking the lock first lets checkout read the lines after coordinating with other writes to the basket. Only clear a context if it has no pending work that the operation needs to preserve.

To check this path, first load the lines into the checkout context. Commit an increase from a different context, then call checkout with the original context and without a posted override for the changed line. Check the saved order through a third context. The omitted value matters: this test checks stale database reads, not whether checkout should accept an older quantity supplied by the form.

## Why it matters

A lock protects the database rows, not the copies the request already holds. A clean-context test can pass even when a real page request reuses those copies. Placing the write before the line read also avoids relying on a later quantity save to protect data that checkout has already read.

## Evidence

- PR #12 adds `src/Infrastructure/Data/EfUnitOfWork.cs`, which clears the change tracker before opening the transaction.
- `src/ApplicationCore/Services/CheckoutService.cs` calls `GetByIdAsync` and `UpdateAsync` for the basket before `SetQuantities`.
- `CheckoutOfTrackedBasketIncludesCommittedQuantityIncrease` in `tests/IntegrationTests/Checkout/CheckoutConcurrencyTests.cs` loads the basket with its lines, commits a quantity of `4` from another context, and checks out with `NoQuantityChanges`. A fresh context checks that the order has four units and the basket is gone.
