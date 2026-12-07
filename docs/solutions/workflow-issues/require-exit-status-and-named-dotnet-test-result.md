---
module: Filtered .NET test jobs
date: 2026-12-07
problem_type: workflow_issue
component: testing_framework
severity: medium
audience: both
related_components:
  - development_workflow
tags:
  - dotnet-test
  - trx
  - test-filters
  - skip-handling
applies_when:
  - A job must prove that a particular filtered .NET test ran and passed.
  - The same test is allowed to skip in ordinary suite runs.
---
# Require both a successful test command and the named result

## Context

A filtered `dotnet test` command can exit zero when it selects no tests or when the selected test skips. The reverse is also possible: a failed command can leave a report with a passing result. Finding `outcome="Passed"` in a report fragment does not establish that the command or report completed.

## Solution

Fail where the missing setup occurs. For the stored-order reader, `ESHOP_UPGRADE_CHECK_REQUIRED` turns missing inputs into test failures when the dedicated runner requests the check. Ordinary test runs can still skip without SQL Server.

Keep the results check as a backstop for failures the test cannot report itself, such as a filter that no longer selects it. Use `dotnet test --logger trx` to produce an XML test results file and keep the command's exit status. Require zero status and a fresh report that parses in full and contains exactly one `UnitTestResult` for the intended reader with outcome `Passed`. Do not let either signal override the other.

Test each signal on its own. A well-formed report with `NotExecuted` must fail even if the command succeeds. A passing report must not rescue a failed command. A report cut off after a passing result must also fail. These cases need no database.

## Why it matters

Maintainers read a passing job as evidence that the compatibility check actually ran. Checking both signals prevents a skipped reader, a broken filter, or an interrupted test process from giving that assurance.

## Evidence

PR #10 sets required mode and preserves the test command's exit status in `tests/UpgradeChecks/run-stored-order-check.sh`. `tests/IntegrationTests/UpgradeChecks/StoredOrderUpgradeCheck.cs` fails on missing inputs in required mode. `tests/UpgradeChecks/reader-result-check.sh` parses the XML and checks the result count, test name, and outcome. `tests/UpgradeChecks/reader-result-check.test.sh` covers a skip, an empty result set, and a truncated report. `tests/UpgradeChecks/run-stored-order-check.test.sh` pairs a passing report with a nonzero test exit status and expects failure.
