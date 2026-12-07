---
module: Checkout integration tests
date: 2026-12-07
problem_type: design_pattern
component: testing_framework
severity: medium
audience: both
related_components:
  - data_model
  - service_layer
tags:
  - checkout
  - concurrency
  - sqlite
  - rollback
applies_when:
  - A relational test starts two operations that write to the same record
  - The test provider can serialize writes earlier than the provider used by the app
---
# Separate proof of overlap from proof of rollback

## Context

Two checkout tasks can leave one order and no basket even if the second task starts after the first commits. Repeating the test does not turn that final state into evidence of overlap. A barrier that waits for both order inserts has a different problem: the SQLite checkout can wait at transaction start, before the second insert is reachable.

## Solution

Signal before the point that can block. In `OverlappingCheckoutsOfOneBasketPlaceExactlyOneOrder`, each context signals at `TransactionStartingAsync`. The checkout that reaches the order insert waits for the other context’s signal before it can continue to commit. Use a timeout to fail the test when the signal is missing, not to infer that the database made the other request wait. This proves that both requests reached the transaction boundary before the winner committed, not that both transactions acquired a lock or inserted an order.

Exercise the later conflict separately. The checkout test removes the basket and its lines on the active transaction just before the normal delete save. That makes the delete encounter missing rows after the order save. A fresh context checks that the rollback removed the order, and the test checks that the basket and its quantity survived. This injection checks rollback and error handling; it does not reproduce a separately committed winner or SQL Server’s lock ordering.

## Why it matters

A test that checks only the final order count can pass while the rollback path is broken. A test that only injects a failed delete can pass without exercising two requests. Keep the two assertions separate so a provider that serializes writes does not hide either gap.

## Evidence

- PR #12 adds `SignalOnTransactionStartInterceptor`, `HoldAfterOrderInsertInterceptor` and `RemoveBasketBeforeDeleteInterceptor` in `tests/IntegrationTests/Checkout/CheckoutInterceptors.cs`. The last interceptor uses the checkout transaction when it removes the rows.
- `tests/IntegrationTests/Checkout/CheckoutConcurrencyTests.cs` waits for the competing transaction-start signal in the overlap test. Its separate `DeleteThatFindsBasketAlreadyRemovedRollsBackTheOrder` test asserts `BasketNotFoundException`, no saved order, and an intact basket with quantity `2`.
