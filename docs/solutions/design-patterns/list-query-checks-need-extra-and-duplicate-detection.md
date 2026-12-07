---
module: tests/IntegrationTests/UpgradeChecks
date: 2026-12-07
problem_type: design_pattern
component: testing_framework
severity: medium
audience: both
related_components:
  - StoredOrderComparison
  - StoredOrderWriter.Net6
  - CustomerOrdersWithItemsSpecification
tags:
  - upgrade-check
  - test-fixtures
  - list-queries
  - completeness
applies_when:
  - A test compares a list query's results against a recorded manifest
  - The query filters by a key such as a buyer id
---

# A list-query check must catch extra and duplicate rows, and its fixture must be able to fail

## Context

The upgrade check compares orders read back from SQL Server against a manifest the .NET 6 writer recorded. `StoredOrderComparison.FindMismatches` walks the recorded orders and looks each one up by id. That works for a by-id read. PR #22 adds a read by buyer through `CustomerOrdersWithItemsSpecification`, which returns a list.

A list can go wrong in ways a by-id lookup cannot. It can return another buyer's order, an order nobody recorded, or the same order twice. `FindMismatches` never looks at returned orders it did not expect, so it misses all three. Also, before this change the writer gave every order its own buyer. With one order per buyer, a query that returned only one order, or skipped the buyer filter in some ways, still matched the manifest.

## Solution

Check the list in both directions, in `StoredOrderComparison.FindBuyerPathMismatches`:

- For each returned order id, report it when it is not recorded for this buyer, and report it when it came back more than once.
- Keep only the first copy of each recorded id, then pass those to `FindMismatches` for missing orders and line details. Keeping one copy stops `ToDictionary` from throwing on a duplicate before the labelled message is reported.
- Prefix each message with the read path and buyer through `LabelReadPath`, so a failure names the query that broke.

Make the fixture able to fail: the writer now saves two orders for `upgrade-check-buyer-1` and one for `upgrade-check-buyer-2`. The manifest records each order's `BuyerId`, so the reader queries by the writer's value and never repeats the writer's naming rule.

## Why it matters

A comparison that iterates only expected records reports a list query as correct when it returns too much. A fixture with one row per key cannot show a query that returns too little. Both gaps let a broken order history pass the check and reach customers.

## Evidence

- PR #22, `tests/IntegrationTests/UpgradeChecks/StoredOrderComparison.cs`: `CompareBuyerOrders` reports `returned but not recorded for this buyer` and `returned {count} times`, with a comment that `FindMismatches` walks only the recorded orders. It builds `firstCopyById` from the first copy of each id.
- PR #22, `tests/IntegrationTests/UpgradeChecks/StoredOrderComparisonTests.cs`: `BuyerPathReturningAnotherBuyersOrderIsReported`, `BuyerPathReturningAnOrderTheWriterNeverRecordedIsReported` and `BuyerPathReturningTheSameOrderTwiceIsReportedOnce` cover each case.
- PR #22, `tests/UpgradeChecks/StoredOrderWriter.Net6/Program.cs`: `OrdersToSave` gives `BuyerWithTwoOrders` two orders and `BuyerWithOneOrder` one, replacing the per-index buyer name. `tests/IntegrationTests/UpgradeChecks/StoredOrderManifest.cs` adds `BuyerId` to `RecordedOrder`.
