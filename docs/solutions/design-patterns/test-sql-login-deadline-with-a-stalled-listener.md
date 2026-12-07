---
module: SQL Server readiness checks
date: 2026-12-07
problem_type: design_pattern
component: database
severity: medium
audience: both
related_components:
  - testing_framework
  - infrastructure
tags:
  - sql-server
  - sqlclient
  - readiness
  - cancellation
applies_when:
  - A SQL Server readiness loop promises a deadline across login retries.
---
# Test the readiness deadline with a stalled SQL Server login

## Context

A port accepting connections does not mean SQL Server can finish a login. Testing an unused port only exercises a refused connection. In that case, a retry loop can check its deadline between failures and look correct even if it cannot stop an attempt that never returns.

## Solution

Use one cancellation deadline for the whole wait. Pass the same token to `SqlConnection.OpenAsync` and to the delay between attempts. Do not start a new budget on each retry.

To verify the stored-order writer's 60-second budget without SQL Server, bind a TCP listener to a free loopback port. Let the connection open but send no SQL Server login response. Point `ESHOP_UPGRADE_CHECK_CONNECTION` at that port with `Connect Timeout=0` so the client's separate timeout does not end the attempt first. Invoke the writer with `write` and a temporary manifest path. Expect a nonzero exit with `SQL Server not reachable within 60 seconds.` Give the process a slightly longer external timeout so the test itself cannot hang.

## Why it matters

A retry count or a clock check between attempts cannot stop a stalled login. The local listener isolates that case from SQL Server installation, credentials, database creation, and container startup. It checks the readiness budget, not whether the full upgrade works.

## Evidence

PR #10 sets `ServerWaitLimit` to 60 seconds in `tests/UpgradeChecks/StoredOrderWriter.Net6/Program.cs`. `WaitForServerAsync` creates one `CancellationTokenSource` from that limit and passes its token to both `OpenAsync` and `Task.Delay`. The writer reports the readiness failure before calling the database creator.
