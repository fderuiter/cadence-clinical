# ADR-PLATFORM-20261207-dotnet-11-platform-upgrade: .NET 11 Platform Upgrade

- **ID:** ADR-PLATFORM-20261207-dotnet-11-platform-upgrade
- **Date:** 2026-12-07
- **Last-Revised:** 2026-12-07
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2233, ADR-2527
- **Related-ADRs:** ADR-2533, ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** global.json, Directory.Build.props, .github/workflows/ci.yml, tests/Cadence.UnitTests/Testing/ContainerImagePinTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

[ADR-2233](../2026-09-02-migration-to-dotnet-10-architecture-and-standards.md)
put every Cadence service, tool and test on .NET 10 / C# 14 with EF Core 10, and
[ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md)
locks the framework packages to one servicing cohort and fails compilation
(`CADDEP001`) when a package from a later .NET major resolves.

.NET 11 shipped on 2026-11-10 (runtime 11.0.0, SDK 11.0.100). It is a
Standard-Term Support release, supported until 2028-11-14. EF Core 11.0.0,
Npgsql and Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0, and Aspire 17.0.1 ship
for it. Phase 5C-2 moves more code into `products/`; doing the runtime upgrade
first keeps that reorganization off a framework that is about to move, and keeps
this upgrade free of reorganization churn.

## 2. Decision Drivers & Constraints

- **Pure platform change:** No product moves, features or business logic
  changes. Only targeted fixes that .NET 11 breaking changes require.
- **Clinical data integrity:** Behavioral changes in serialization, rounding and
  persistence must not change what a clinical record means. The GxP audit
  interceptor and audited writes (PRD-SYS-001) and the Merkle-chained audit
  ledger (PRD-SYS-003) must behave exactly as before.
- **Gates unchanged:** Warnings stay errors. Architecture, GxP, RLS, ADR,
  frontend and dependency-alignment gates keep their strength. The
  `LegacyRatchetTests` ceilings stay where they are.
- **Portable tooling:** SDK discovery stays environment-agnostic, with no OS- or
  user-specific paths.

## 3. Options Considered

### Option 1: Stay on .NET 10 (LTS, supported until 2028-11-10)

- **Overview:** Defer the upgrade until .NET 12 LTS.
- **Pros:**
  - ✅ No migration work now. Longer support window per release.
- **Cons:**
  - ❌ Phase 5C-2 and later phases are built on a framework that must then be
    upgraded under a larger, reorganizing code base.
  - ❌ The OpenTelemetry and AWSSDK caps that .NET 10 forced
    (ADR-2527, #5944) stay in place.

### Option 2: Upgrade the whole solution to .NET 11 in one pure platform change (Selected)

- **Overview:** Move the SDK, target framework, language version, servicing
  cohort, EF Core, Npgsql, Aspire, containers, CI and setup scripts together, and
  fix only what .NET 11 breaks.
- **Pros:**
  - ✅ One cohort, one SDK and one container base, so ADR-2527 alignment holds.
  - ✅ The upgrade lands before the next reorganization phase.
- **Cons:**
  - ❌ STS support ends 2028-11-14, so .NET 12 LTS must follow before then.

### Option 3: Upgrade project by project

- **Overview:** Multi-target or move services one at a time.
- **Cons:**
  - ❌ Splits the servicing cohort that `CADDEP001`–`CADDEP003` forbid.
  - ❌ Two SDKs, two container bases and two test matrices for the duration.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** It keeps one aligned dependency cohort and lands before
  Phase 5C-2. The breaking changes are few and each has a targeted fix.

### Versions

| Component                  | Before         | After                                       |
| -------------------------- | -------------- | ------------------------------------------- |
| SDK (`global.json`)        | 10.0.x         | 11.0.100                                    |
| Target framework, language | net10.0, C# 14 | net11.0, C# 15                              |
| `DotNetServicingVersion`   | 10.0.15        | 11.0.0                                      |
| EF Core, `dotnet-ef`       | 10.0.15        | 11.0.0                                      |
| Npgsql, EF Core provider   | 10.x           | 11.0.0                                      |
| Aspire                     | 13.6.5         | 17.0.1                                      |
| Container images           | sdk/aspnet 10  | sdk 11.0.100, aspnet 11.0.0 (digest pinned) |

Microsoft.Extensions.AI (10.11.1), OpenTelemetry (1.20.x), MassTransit (8.5.12,
the last release before the commercial licence), IdentityModel and the analyzers
keep their versions. Dependabot proposes their next versions as ordinary
reviewed bumps.

### Hardware baseline

.NET 11 raises the x86/x64 baseline from x86-64-v1 to x86-64-v2 (adds CX16,
POPCNT, SSE3, SSSE3, SSE4.1 and SSE4.2). Every host, CI runner and container node
must meet it. The runtime does not start on older processors or on emulators
that do not expose those instructions.

### OpenAPI

ASP.NET Core 11 generates OpenAPI 3.2 by default. Cadence pins its documents to
OpenAPI 3.1 (`OpenApiOptions.OpenApiVersion = OpenApi3_1` in
`CadenceTelemetryExtensions` and `CadenceModuleRegistration`). The published
contracts in `docs/openapi`, the generated `docs/api` pages and the web client
(`openapi-typescript` 7) stay on the 3.1 line they were validated against. The
.NET 11 generator also describes the same wire format more precisely: it orders
responses by status code, marks nullable references as `oneOf` with `null`, gives
polymorphic subtypes `type: object`, stops marking non-null collections as
nullable, and types responses it previously left untyped. The documents and the
web client types were regenerated. The web and participant-portal type checks
pass. Moving to 3.2 is a later, separate decision.

### Breaking changes and their fixes

- **Framework-provided packages (NU1510):** On net11.0, the
  `Microsoft.Extensions.*.Abstractions` and `Options` packages come from the
  shared framework. The explicit references in the kernel, rules, standards,
  storage and templating projects, and the dead central pins, were removed.
- **EF Core 11:** `GetQueryFilter()` was removed. Tenancy reads the anonymous
  filter with `FindDeclaredQueryFilter(null)`. The obsolete
  `ExecuteSqlInterpolated(Async)` and `FromSqlInterpolated` calls moved to
  `ExecuteSql(Async)` and `FromSql`, which parameterize interpolated values the
  same way. In addition, EF Core 11 no longer promotes `.Property(...)` calls on
  collection-typed members to primitive collections, which caused
  `a.Scope.Contains(node)` on `kernel.activity_entries.scope` (`text[]`) to fail
  SQL translation. All nine array/`List<string>` mappings across
  `KernelDbContext`, `ExecutionDbContext` and `ExecutionModuleDbContext` moved
  from `.Property(...)` to `.PrimitiveCollection(...)`, restoring GIN-indexable
  `a.scope @> ARRAY[@node]::text[]` translation (`ToQueryString()`). No model
  changed, and no migration was added.
- **Npgsql 11 `NpgsqlDataSource.ConnectionString`:** When `PersistSecurityInfo`
  is `false` (the default), Npgsql 11 strips the password from
  `NpgsqlDataSource.ConnectionString`, so `DbContext.Database.GetConnectionString()`
  no longer carries credentials for contexts backed by a keyed
  `NpgsqlDataSource`. An audit of production callers confirmed none open raw
  connections from `Database.GetConnectionString()` (they only inspect
  `SearchPath` or build cache keys). Integration test helpers in
  `RandomizationPostgresTests` and `DelegationMigrationCutoverPostgresTests` now
  open raw application-role connections through the host's keyed
  `NpgsqlDataSource`, preserving RLS verification.
- **`IStartupValidator` (SYSLIB0066):** Startup validation uses
  `IAsyncStartupValidator`, which `ValidateOnStart()` registers for the same
  validator and which throws the same `OptionsValidationException`.
- **Aspire 17:** `Aspire.AppHost.Sdk` (ASPIRE012) and `AddProject<TProject>` are
  deprecated in favour of `Microsoft.NET.Sdk` with `AddDotnetProject`, whose
  `DotnetProjectResource` is an executable resource, not a project resource. The
  AppHost keeps its project resources through one helper that is the only call
  site of the obsolete API, with a scoped suppression. Migrating the 20 resources
  is deferred to its own change.
- **System.Text.Json init-only properties:** From .NET 11, a source-generated
  setter for an `init` property runs only when the JSON contains it, so an
  omitted property keeps its initializer. `ProtocolDesign.SchemaVersion` had
  relied on the old reset-to-zero behaviour to reject documents without a schema
  version. It is now `[JsonRequired]`, so such documents stay invalid
  (K.Protocol.ContentInvalid). An audit of every source-generated context found no
  other property whose meaning depended on the reset. The other changes turn
  missing lists and strings into empty values instead of `null`.
- **Removed .NET 10 workarounds:** The `FloorNativeAotPacks` target, the
  OpenTelemetry `>= 1.21.0` and AWSSDK `>= 4.1.0` Dependabot ignores, and their
  validator checks existed only because those versions needed .NET 11
  framework packages. `CADDEP001` now rejects .NET 12 packages.

### Decimal and rounding audit

.NET 11 makes `Math.Round(double, digits)` correctly rounded, and makes `double`
and `decimal` conversions correctly rounded. Money (Payments wallets, expense
claims, grant ledgers) is `decimal` end to end and rounds with
`Math.Round(decimal, 2)`, which did not change. No money path converts between
`double` and `decimal`. The `double` rounding sites are UCUM unit
normalization (Lens and Execution, four decimals), DSUR exposure years (Vigil),
CGT adherence, greenlight percentages, quiz scores and OCR heuristics. They can
differ from .NET 10 only in the last place, for inputs that .NET 10 rounded
incorrectly. Their unit and product suites pass unchanged on .NET 11.

## 5. Consequences & Trade-offs

- **Positive Impact:** The solution runs on the current runtime with one aligned
  cohort. Phase 5C-2 builds on it. The .NET 10 workarounds are gone.
- **Negative Impact / Technical Debt:** STS support ends 2028-11-14. The AppHost
  still uses the deprecated Aspire SDK and `AddProject<TProject>`. Hosts need
  x86-64-v2 processors. OpenAPI stays on 3.1 while the platform default is 3.2.
- **Mitigation Strategy:** Plan the .NET 12 LTS upgrade before 2028-11-14 under
  the same cohort rules. Migrate the AppHost to `AddDotnetProject` in its own
  change. Revisit OpenAPI 3.2 when the client generator supports it.

## 6. Implementation & Verification

- **Affected Repositories / Services:** All .NET projects. `global.json`,
  `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`,
  `.config/dotnet-tools.json`, `docker/Dockerfile.dotnet`, the devcontainer,
  `.github/workflows/ci.yml`, `.github/dependabot.yml`,
  `scripts/resolve_dotnet_env.sh`, the setup scripts and `.githooks/pre-commit`.
  The CI job is renamed ".NET 11 C# xUnit Verification". The `main` ruleset
  requires only the "CI Gate" and "Check for Merge Conflicts" contexts, so the
  rename needs no ruleset change.
- **Verification Plan:** The solution builds with zero warnings. The
  architecture, unit, kernel consumer, integration (PostgreSQL 18) and product
  suites pass in CI. `ContainerImagePinTests` pins the cohort versions, the
  `CADDEP001` .NET 12 probe and the container digests. `cadence migrations
verify` reports no pending model changes for every module, including the six
  Folio eCRF `execution` migrations. `cadence check openapi` and `api-clients`
  keep the 3.1 contracts and the web client in step.
