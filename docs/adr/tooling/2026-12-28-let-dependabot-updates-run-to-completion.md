# ADR-TOOLING-20261228-let-dependabot-updates-run-to-completion: Let Dependabot Updates Run to Completion

- **ID:** ADR-TOOLING-20261228-let-dependabot-updates-run-to-completion
- **Date:** 2026-12-28
- **Last-Revised:** 2026-12-28
- **Status:** Accepted
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2527
- **Related-ADRs:** ADR-2508, ADR-2524, ADR-2525, ADR-2533, ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels
- **Enforced-By:** tests/Cadence.UnitTests/Testing/ContainerImagePinTests.cs, tests/Cadence.UnitTests/Packages/AdrPackageJsonChangeTests.cs, tests/Cadence.ArchitectureTests/Architecture/TemplateSourceBoundaryTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001

---

## 1. Context & Problem Statement

Dependabot has run weekly since November, yet by 28 December five NuGet packages had newer versions that no pull request
ever offered, and every npm pull request failed the required checks. The job logs give four separate causes:

1. **The NuGet job never finished.** Dependabot repeats a full discovery of the solution, about four minutes, for each
   dependency group. With twelve groups the 28 December job reached the catch-all group, `nuget-other`, at 07:28:34 and
   was stopped at 07:29:02 by the 55 minute limit. `AWSSDK.S3`, `ModelContextProtocol.AspNetCore`, `Scalar.AspNetCore`,
   `SSH.NET` and `System.CommandLine` are all in that group.
2. **Any version bump in the root `package.json` demanded an ADR.** Dependabot cannot write one, so #6736 and #6738
   failed the `adrs` gate.
3. **A catalog bump split the lockfile.** VitePress brings its own `vite`, `vue` and `@vitejs/plugin-vue`. Dependabot
   moved only the catalog entry, the VitePress copy stayed behind, and #6737 failed the multi-version ratchet.
4. **Two unrelated NuGet packages could not reach the same version number.** The `dependencies` gate read any repeated
   literal as a missing cohort property.

## 2. Decision Drivers & Constraints

- **Cohorts stay in lockstep.** ADR-2527's MSBuild properties and pnpm catalog remain the source of truth.
- **Licence and platform holds stay.** MassTransit 9 (ADR-2524), FluentAssertions 8, .NET majors and the PostgreSQL
  image lockstep (ADR-2533) keep their rules.
- **A gate that blocks a routine bump must point at a real problem.**

## 3. Options Considered

### Option 1: Fewer groups and gates that recognise a routine bump (Selected)

- **Pros:**
  - ✅ Four NuGet groups need about 16 minutes of discovery and leave room for the update work.
  - ✅ Patch and minor pull requests can pass on their own; majors still get their own review.
- **Cons:**
  - ❌ One bad package can hold back a larger group until it is ignored or fixed.

### Option 2: Keep one group per cohort and update the remainder by hand

- **Pros:**
  - ✅ Each cohort keeps a small pull request.
- **Cons:**
  - ❌ The packages after the time limit stay invisible, and nothing reports that they were skipped.

## 4. Decision Outcome

- **Chosen Option:** Option 1.
- **NuGet groups:** `dotnet-11-servicing` (ASP.NET Core, EF Core, Extensions, IdentityModel, Aspire, Npgsql, `dotnet-ef`),
  `dotnet-ai`, `dotnet-testing` (test frameworks and analyzers) and `nuget-other`. `DependencyValidatorService` rejects
  more than six.
- **Majors:** `nuget-other` and `npm-other` take minor and patch updates only, so a major opens its own pull request.
- **Limits:** `open-pull-requests-limit` is 10 for NuGet and npm, 5 for GitHub Actions and 2 for each container block. The
  seven day cooldown is unchanged and does not delay security updates.
- **ADR gate:** the root manifest is architectural when a package is added, removed or re-sourced, moves to another
  major version (or another minor below 1.0.0), or when the toolchain sections change. A patch or minor bump is not.
- **Lockfile:** `pnpm-workspace.yaml` overrides `vitepress>vite`, `vitepress>vue` and `vitepress>@vitejs/plugin-vue` with
  `catalog:`.
- **Repeated literals:** the gate compares packages of one family, such as `OpenTelemetry.Instrumentation.*`. The
  `Anthropic.*` platform packages release on separate version lines and are exempt.
- **Fluid.Core 3:** its hold is gone. `FluidTemplateRenderer` builds immutable options once and reads members through the
  snake-case comparer, which also accepts the .NET and camel-case spellings, so hosts no longer register model types.
  A template can read every public member its model reaches, as the old automatic registration already allowed. Templates
  therefore come only from resources embedded in the module that renders them, which an architecture test now enforces.

## 5. Consequences & Trade-offs

- **Positive Impact:** the weekly NuGet job reaches every package, and a routine npm pull request can go green unattended.
- **Negative Impact / Technical Debt:** `Microsoft.CodeAnalysis.NetAnalyzers` stays on 9.0.0. Version 11.0.101 reports
  4,412 findings under 40 rules, most of them test names with underscores (CA1707).
- **Mitigation Strategy:** triage those rules in a change of their own.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `.github/dependabot.yml`, `packages/tooling_core`, `packages/templating`,
  `products/vigil`, `apps/{ctms,notifications,safety}`, `pnpm-workspace.yaml`.
- **Verification Plan:**
  - `ContainerImagePinTests` and `AdrPackageJsonChangeTests` cover the group limit, the repeated-literal rule and the ADR
    rule in both directions.
  - Raising only the `vite` catalog entry with `pnpm install --lockfile-only` leaves one `vite` version in the lockfile.
  - Every template rendered by 305 unit tests was compared between Fluid 2.41.2 and 3.0.1. All outputs match byte for
    byte except the study ODM template, where Fluid 3 omits blank lines; its canonical XML is identical.
