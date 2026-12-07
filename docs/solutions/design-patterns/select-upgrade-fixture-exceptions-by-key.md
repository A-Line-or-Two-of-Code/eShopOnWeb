---
module: SQL Server upgrade checks
date: 2026-12-07
problem_type: design_pattern
component: database
severity: medium
audience: both
related_components:
  - testing_framework
tags:
  - upgrade-check
  - fixture-identity
  - readback
applies_when:
  - A fixture writer changes selected rows and builds the expected readback values from the same entities it saves.
---
# Select special-case upgrade fixture rows by key

## Context

The SQL Server upgrade check uses a manifest, a file in which the .NET 6 writer records what the .NET 10 reader should load. That file describes the entities after the writer has prepared them for saving. It is not an independent record of which fixture rows the writer meant to change.

## Solution

Select the row at the point where the writer applies the special value. In the stored-order fixture, derive the product IDs from the fixture lines with `PictureUri` set to `null`. Use those IDs to select the tracked items before saving. Do not pair the fixture and tracked collections by position. Use `CatalogItemId` here because the fixture uses each product once. If a fixture repeats products, use a key that distinguishes the intended order line.

Keep the reader's two checks separate. The presence check ensures the manifest includes a line with no picture. The readback comparison checks that the line comes back with its recorded product ID, name, and null picture. Neither check decides which product the writer should have selected.

## Why it matters

If the writer clears product 206 instead of product 207, it can record the same mistake it writes. A reader that requires any null picture and compares only against that record can still pass. Selecting by the fixture key prevents this error at the write without making the reader maintain a second list of fixture products.

## Evidence

PR #21 adds product 207 with a null picture in `tests/UpgradeChecks/StoredOrderWriter.Net6/Program.cs`. `ClearPicturesOfLinesWithoutOne` derives the set of product IDs from the fixture and filters tracked items by `CatalogItemId` before `SaveChangesAsync`.

In `tests/IntegrationTests/UpgradeChecks/StoredOrderComparison.cs`, `DescribeMissingNullPictureLine` checks for any recorded line with a null `PictureUri`. `tests/IntegrationTests/UpgradeChecks/StoredOrderUpgradeCheck.cs` asserts that check before loading the orders. `tests/IntegrationTests/UpgradeChecks/StoredOrderComparisonTests.cs` adds a case that expects a `PictureUri` mismatch when a line recorded with no picture reloads with a URL.
