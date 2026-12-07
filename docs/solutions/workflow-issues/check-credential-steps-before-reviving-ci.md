---
module: Repository automation
date: 2026-12-07
problem_type: workflow_issue
component: development_workflow
severity: high
audience: both
related_components:
  - tooling
tags:
  - github-actions
  - sdk-upgrade
  - repository-token
applies_when:
  - A toolchain update will let a previously failing workflow pass an early step.
  - A later step passes a repository token to a third-party action.
---
# Check credential use before repairing a failing workflow

## Context

A workflow can list the same triggers and permissions before and after an upgrade but do more with its token afterward. If an early build fails, a later step that expects a successful build does not run. Correcting the SDK can change that even when the later step is untouched.

## Solution

Read past the step you are fixing. Check what each newly reachable step runs, which events reach it, and which credentials it receives. If the workflow no longer provides a needed result, remove it rather than repairing it. If its result is still needed, verify the action and restrict the token and triggers before restoring the workflow.

## Why it matters

Updating every SDK entry looks consistent, but here it would have preserved a third-party action that took the repository token. Removing obsolete code navigation let the project keep its build and test checks without restoring that access path.

## Evidence

PR #3 deletes `.github/workflows/richnav.yml`. The deleted workflow installed .NET `3.1.x` and ran the solution build before invoking `microsoft/RichCodeNavIndexer@v0.1` with `github.token`. Its triggers included `push` and `pull_request`. The same PR updates `.github/workflows/dotnetcore.yml` to install .NET `10.0.x` and retains the solution build and test steps.
