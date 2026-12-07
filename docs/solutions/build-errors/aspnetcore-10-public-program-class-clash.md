---
module: Web host startup
date: 2026-12-07
problem_type: build_error
component: api_layer
severity: medium
audience: both
related_components:
  - testing_framework
tags:
  - aspnetcore-10
  - top-level-statements
  - webapplicationfactory
applies_when:
  - Upgrading a host that uses top-level statements to ASP.NET Core 10
  - A test project references more than one web host project
---
# ASP.NET Core 10 makes the top-level Program class public

## Context

Both `src/Web/Program.cs` and `src/PublicApi/Program.cs` use top-level statements, so the compiler generates a class named `Program` for each. On ASP.NET Core 10 that generated class is public unless the project declares it. A test project that references both hosts then sees two public `Program` types, and `WebApplicationFactory<Program>` becomes ambiguous.

## Solution

In the host that tests should not reach by that name, declare the class at the end of Program.cs:

```csharp
// ASP.NET Core 10 makes the top-level Program class public unless the project declares it.
// Keeping it internal stops it clashing with PublicApi's public Program in projects that reference both.
internal partial class Program { }
```

This repository keeps PublicApi's `Program` public, because `tests/PublicApiIntegrationTests` builds `WebApplicationFactory<Program>` from it, and makes Web's internal.

A related limit: the two hosts cannot both start in one test process, because PublicApi's endpoint scan fails on an assembly that the Web host loads. Tests that need both hosts check each host in its own test project.

## Why it matters

The error appears only in projects that reference both hosts, so the retarget itself builds and the failure points at test code. Without the comment, a later cleanup could delete the empty class and bring the clash back.

## Evidence

PR #3 adds `internal partial class Program { }` with the explaining comment to `src/Web/Program.cs`. `tests/PublicApiIntegrationTests/AuthEndpoints/ConfiguredSigningKeyTest.cs` uses `WebApplicationFactory<Program>` for PublicApi. The class summary in `tests/FunctionalTests/Web/WebIssuedTokenWithConfiguredKeyTest.cs` states that the two hosts cannot start in one test process.
