---
module: Standalone Web container setup
date: 2026-12-07
problem_type: design_pattern
component: infrastructure
severity: medium
audience: both
related_components:
  - development_workflow
tags:
  - docker
  - shell
  - credential-handling
applies_when:
  - Moving a secret out of Docker arguments when operators can prepare it in more than one place
---
# Map Docker credentials where the command runs

## Context

Map the password into Docker’s environment at the invocation so both documented setup paths work. Operators can enter `ESHOP_ADMIN_PASSWORD` through the Dockerfile’s hidden prompt or set it through `README.md` and copy only the run command. If the mapping runs only after the Dockerfile prompt, the second path skips it.

## Solution

Keep `ESHOP_ADMIN_PASSWORD` as the operator-facing variable. Put `Identity__Administrator__Password="$ESHOP_ADMIN_PASSWORD"` immediately before `docker run`. In Bash, this assignment supplies the value to that command’s environment without a separate shell-wide export. Pass `-e Identity__Administrator__Password` so Docker receives the variable name as an argument, not the value.

Check the exact documented shell lines with a dummy password and a stand-in for `docker`. In one fresh Bash session, run the full Dockerfile example. In another, use the README setup and run only the Docker invocation. In both cases, check that the stand-in gets the exact dummy value in its environment and only the variable name after `-e`. Do not set `Identity__Administrator__Password` in advance: that would let the check pass even if the example omitted the mapping.

## Why it matters

A hidden prompt protects terminal input, not the arguments a process monitor can record. Passing only the name avoids that exposure, but it does not supply a missing value. Testing only the full example can miss a broken handoff for operators who prepare the credential separately.

## Evidence

PR #32 changes `src/Web/Dockerfile:17-19` to put the password assignment before `docker run` and use the bare `-e Identity__Administrator__Password` flag. To verify the path that skips the Dockerfile prompt, use the setup in `README.md` and run only that invocation.
