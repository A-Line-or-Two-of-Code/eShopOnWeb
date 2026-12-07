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
  - manifest
  - vacuous-pass
  - fixture-coverage
applies_when:
  - A reader test checks stored data by walking a manifest the writer produced, and an edge case must stay covered
---
# Check that each edge case is present, not only that recorded rows match

## Context

The SQL Server upgrade check runs in two steps. First, the .NET 6 writer saves orders and lists them in a manifest, which is a file of what it stored. Then the .NET 10 reader test loads those orders and compares each line with the manifest, using `StoredOrderComparison.FindMismatches`.

That comparison only visits lines the manifest lists. If someone later removes the line with no picture from the writer's fixture, the manifest stops listing it and the comparison has nothing to check. The test still passes, but it no longer tests a row with a NULL `ItemOrdered_PictureUri`.

## Solution

For each edge case the upgrade check must cover, add a small pure function that reads the manifest and returns a reason when the case is missing, or `null` when it is there. The reader test asserts this before the comparison runs:

```csharp
var missingNullPictureLine = StoredOrderComparison.DescribeMissingNullPictureLine(manifest.Orders);
Assert.True(missingNullPictureLine is null, missingNullPictureLine);
```

Keep the presence check out of `FindMismatches`. The existing comparison tests use a fixture where every line has a picture URL. If the presence rule were part of the comparison, all of those tests would fail for a reason unrelated to what each one tests. As a separate function, it gets its own database-free tests: a manifest where every line has a URL is rejected, a manifest with a null-picture line is accepted, and an empty manifest is rejected.

The presence check only proves that the case exists. Which row should carry it is a separate question, covered in `design-patterns/select-upgrade-fixture-exceptions-by-key.md`.

## Why it matters

A comparison driven by the manifest cannot fail on a row the manifest never lists. Fixture edits, refactors and "cleanups" can remove an edge case without anyone noticing, and the green test hides it. The presence check turns "the null-picture row is no longer tested" into a failing test with a plain message, instead of lost coverage nobody sees.

The same applies to any edge case the upgrade check should keep, such as a line with no image or a row that uses an old default. Give each case its own presence check rather than relying on the fixture to keep it by habit.

## Evidence

PR #21:

- `tests/IntegrationTests/UpgradeChecks/StoredOrderComparison.cs` adds `DescribeMissingNullPictureLine`. Its remarks note that the line-by-line comparison only checks recorded lines, so a writer that never stored a null picture would pass it.
- `tests/IntegrationTests/UpgradeChecks/StoredOrderUpgradeCheck.cs` asserts that check in `OrdersSavedByDotNet6ReadBackIntactOnSqlServer` before it builds the `CatalogContext` options.
- `tests/IntegrationTests/UpgradeChecks/StoredOrderComparisonTests.cs` adds `ManifestWithOnlyPictureUrlsIsReportedAsMissingANullPictureLine`, `ManifestWithANullPictureLineIsAccepted` and `EmptyManifestIsReportedAsMissingANullPictureLine`. The existing `RecordedOrders` fixture, where every line has a URL, and the tests that use it are unchanged.
- The PR body records that `dotnet test ./eShopOnWeb.sln --configuration Release` exited with code 0. The end-to-end run against SQL Server was not done locally. That run belongs to the CI job, and its checks had not finished when this was written.
