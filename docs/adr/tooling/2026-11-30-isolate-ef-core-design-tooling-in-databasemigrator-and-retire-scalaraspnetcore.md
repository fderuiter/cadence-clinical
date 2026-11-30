# ADR-TOOLING-20261130-isolate-ef-core-design-tooling-in-databasemigrator-and-retire-scalaraspnetcore: Isolate EF Core design tooling in DatabaseMigrator and retire Scalar.AspNetCore

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Every persistence library and clinical microservice in the monorepo was compiling, restoring, and publishing compiler and templating assemblies that belong exclusively to offline schema migration tooling (PRD-SYS-001). Specifically, `packages/database/src/Cadence.Database.csproj` declared an unconditional `<PackageReference Include="Microsoft.EntityFrameworkCore.Design" />` without `PrivateAssets="all"`, even though zero source files in `Cadence.Database` reference `Microsoft.EntityFrameworkCore.Design`. Because NuGet marks `Microsoft.EntityFrameworkCore.Design` with `DevelopmentDependency=true`, adding `<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />` in downstream persistence manifests (`Cadence.Kernel.Persistence`, `Cadence.Modules.Intelligence`, `Cadence.Modules.Execution`, `Cadence.Apps.Execution`, `Cadence.Apps.Etmf`, `Cadence.Apps.Notifications`) only suppressed those projects' direct edges while leaving the transitive runtime edge from `Cadence.Database` active across all 18 ASP.NET Core hosts (~12.4 MB of `Microsoft.CodeAnalysis.*`, `Mono.TextTemplating`, `System.CodeDom`, `Humanizer`, and `Newtonsoft.Json` DLLs per published container).

In parallel, `packages/compliance/src/Cadence.Compliance.csproj` carried an unused `Microsoft.AspNetCore.OpenApi` reference that leaked `Microsoft.AspNetCore.OpenApi.SourceGenerators.dll` into `Cadence.Kernel.Application` and into the Native AOT `Cadence.Cli` graph, and every web host and `Cadence.Telemetry` ran the `XmlCommentGenerator` interceptor on every compilation—forcing bespoke MSBuild workarounds (`RemoveOpenApiSourceGenerator` in `Cadence.Kernel.Application.csproj` and `<InterceptorsNamespaces>` in all four test manifests). Finally, all 18 web hosts and `Cadence.Telemetry` shipped `Scalar.AspNetCore` even though clinical OpenAPI exploration is served centrally by `vitepress-openapi` in the VitePress portal (`docs/.vitepress/theme/index.ts`).

## 2. Decision Drivers & Constraints

- **Eliminate design-time compiler assemblies from runtime containers (PRD-SYS-001):** Production microservice images must not package Roslyn (`Microsoft.CodeAnalysis.*`), T4 (`Mono.TextTemplating`), `Microsoft.EntityFrameworkCore.Design`, or `Newtonsoft.Json` via persistence libraries.
- **Single EF Core design host under `K-XS-2`:** `Cadence.DatabaseMigrator` already aggregates every `DbContext` assembly and is explicitly permitted alongside `Cadence.SchemaDocExporter` to reference `Cadence.Kernel.Persistence`.
- **Native AOT & clean kernel boundaries (`KernelLayeringTests`):** `Cadence.Cli` must compile under Native AOT with zero `IL2xxx`/`IL3xxx` suppressions, and `Cadence.Kernel.Application` must remain free of ASP.NET Core and OpenAPI references without custom MSBuild target hacks.
- **Preserve Development OpenAPI JSON & `Cadence.OpenApiExporter`:** Removing `Scalar.AspNetCore` must keep `endpoints.MapOpenApi().AllowAnonymous()` in `Development`, `/openapi/cdisc.json` and `/openapi/{contract}.json` on the API Gateway in `Development`, and `IDocumentTransformer` metadata in `Cadence.Modules.Execution` intact.

## 3. Options Considered

### Option 1: Isolate `Microsoft.EntityFrameworkCore.Design` in `Cadence.DatabaseMigrator`, scope `Microsoft.AspNetCore.OpenApi` assets, and retire `Scalar.AspNetCore` (Selected)

- **Overview:** Remove `Microsoft.EntityFrameworkCore.Design` from `Cadence.Database` and all six persistence/service manifests, place `<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />` solely in `Cadence.DatabaseMigrator.csproj`, pass `--startup-project` targeting `Cadence.DatabaseMigrator` across `MigrationToolingService` (`Add`, `Script`, `List`, `Bundle`, `Optimize`), drop unused `Microsoft.AspNetCore.OpenApi` from `Cadence.Compliance`, set `PrivateAssets="all"` on `Microsoft.AspNetCore.OpenApi` in `Cadence.Modules.Execution` and `PrivateAssets="analyzers"` in `Cadence.Telemetry` and all 18 web hosts, delete `RemoveOpenApiSourceGenerator` and `<InterceptorsNamespaces>`, remove `Scalar.AspNetCore` workspace-wide, and enforce all invariants via `CADDEP005` in `Directory.Build.targets` plus `DependencyValidatorService`.
- **Pros:**
  - ✅ Removes ~12.4 MB of Roslyn/T4/`EF.Design`/`Scalar` binaries from published clinical service images while satisfying PRD-SYS-001.
  - ✅ Eliminates `Microsoft.AspNetCore.OpenApi` and its `XmlCommentGenerator` source generator from `Cadence.Compliance`, `Cadence.Kernel.Application`, `Cadence.Cli` (Native AOT), and all four test projects, retiring both MSBuild workarounds cleanly.
  - ✅ Centralizes interactive API documentation in VitePress (`vitepress-openapi`) while preserving Development `/openapi/v1.json` and gateway `/openapi/{contract}.json` endpoints.
  - ✅ Fails fast at both `dotnet build` (`CADDEP005`) and `cadence check dependencies` / `--pre-commit` if any design-time or retired dependency leaks back into runtime graphs.
- **Cons:**
  - ❌ Raw `dotnet ef` invocations outside `pnpm cadence migrations` must pass `--startup-project packages/tooling_core/src/Cadence.DatabaseMigrator/Cadence.DatabaseMigrator.csproj`.

### Option 2: Keep `PrivateAssets="all"` shields on individual persistence projects and retain `RemoveOpenApiSourceGenerator`

- **Overview:** Leave `Microsoft.EntityFrameworkCore.Design` in persistence projects with `PrivateAssets="all"` and keep custom MSBuild analyzer-removal targets and test `<InterceptorsNamespaces>` properties.
- **Pros:**
  - ✅ Allows ad-hoc `dotnet ef` invocations without `--startup-project` when run directly against a service project.
- **Cons:**
  - ❌ Still restores and compiles Roslyn/EF design packages across multiple projects, leaves fragile MSBuild target workarounds in kernel and test manifests, and retains unused `Scalar.AspNetCore` endpoints across 18 hosts.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Root-causing the transitive leak in `Cadence.Database` and `Cadence.Compliance` eliminates ~12.4 MB of compiler/UI assemblies per service, removes brittle MSBuild source-generator workarounds, keeps `Cadence.Cli` Native AOT compilation completely free of OpenAPI dependencies, and aligns interactive API documentation on the single VitePress portal while meeting PRD-SYS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Smaller container attack surface and image payloads across all 18 web hosts, faster builds without `XmlCommentGenerator` interceptor emission across hosts and test projects, unified `dotnet ef` execution through `Cadence.DatabaseMigrator`, and zero split `Newtonsoft.Json`/`System.CodeDom` graph edges.
- **Negative Impact / Technical Debt:** Developers running `dotnet ef` directly instead of `pnpm cadence migrations` must specify `--startup-project packages/tooling_core/src/Cadence.DatabaseMigrator/Cadence.DatabaseMigrator.csproj` (documented in `packages/tooling_core/README.md`).
- **Mitigation Strategy:** `MigrationToolingService` injects `--startup-project` automatically for all `pnpm cadence migrations` subcommands, `CADDEP005` in `Directory.Build.targets` inspects `ReferenceCopyLocalPaths` on every non-test, non-design-tool build, and `DependencyValidatorService` validates `.csproj` and `Directory.Packages.props` manifests in both CI and `--pre-commit` mode.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `Directory.Packages.props`, `Directory.Build.targets`, `packages/database`, `packages/compliance`, `packages/telemetry`, `packages/kernel`, `packages/tooling_core` (`Cadence.DatabaseMigrator`, `MigrationToolingService`, `DependencyValidatorService`), `apps/intelligence`, `apps/execution/module`, all 18 `apps/*` web hosts, `tests/Cadence.*`, and service scaffolding scripts (`scripts/migrate_service_wizard.*`).
- **Verification Plan:** Validated via `dotnet build Cadence.sln` (`CADDEP001`–`CADDEP005` with zero warnings), `Cadence.ArchitectureTests` (`KernelLayeringTests`), `Cadence.Kernel.ConsumerTests`, `Cadence.UnitTests`, Release `dotnet publish` asset inspection across web hosts and Native AOT `Cadence.Cli`, `Cadence.SchemaDocExporter --verify-only`, `pnpm cadence check openapi`, live `pnpm cadence migrations list/script`, and `pnpm cadence check`.
