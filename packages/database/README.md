# Database Package

## Overview

`Cadence.Database` is the shared EF Core 10 + Npgsql persistence layer for the Cadence services: DbContext
registration, the GxP audit `SaveChangesInterceptor`, shared entity configurations, readiness health checks and
migration application.

---

## Public APIs / Exports

- `AddCadencePostgresDbContext<TContext>()`: registers the service's DbContext against PostgreSQL in its own
  module schema over a single shared `NpgsqlDataSource`, with transient-failure retries, a readiness health check (tag `ready`, served at `/healthz/ready`)
  and migrations. For standalone tenant-isolated schemas, it wires
  `ICurrentTenantAccessor` (`CurrentTenantAccessor` + `ITenantScope`, memoizing active `(tenantCode, tenantId)` resolutions per HTTP request via `RequestTenantResolutionCache` while honoring `ITenantScope.Bind` / `BindScoping` / `Suppress` overrides), `ITenantCodeResolver`
  (`PostgresTenantCodeResolver` over the shared `NpgsqlDataSource` via `kernel.tenant_id_by_code(text)`, caching active mappings for 5 seconds via `IClock` while never caching `null` or inactive tenants), `StandaloneTenantConnectionInterceptor` + scoped `StandaloneDbContextLeaseManager`
  (acquires one connection lease per scoped `DbContext` across reads, audit tip prefetches, `PostgresSigTokenUseStore`, and saves; rebinds `cadence.tenant_id` on mid-scope `ITenantScope` changes; and resets `cadence.tenant_id` to `''` before returning the connection to the pool), and `StandaloneTenantSaveChangesInterceptor`
  (executes a single `StampTenantIdsAsync` and concurrency-token pass per save, blocks cross-tenant mutation, refuses writes when `ICurrentTenantAccessor.IsCurrentTenantReadOnly` is true, validates country/phase/numeric `TenantScopingCaps` including unmodified country/phase columns on modified entities, and enforces advisory-locked per-tenant `ParticipantCount` and `SiteCount` standalone caps, [ADR-SECURITY-20261130](../../docs/adr/security/2026-11-30-fail-closed-json-scoping-guard-and-standalone-row-caps.md)), backing PostgreSQL
  `ENABLE` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation` using `kernel.current_tenant_id()`,
  [ADR-2548](../../docs/adr/2026-11-20-standalone-postgres-rls-and-shared-scope-guards.md)). By default (`enableDefaultGxPAudit: true`), it also registers scoped `IAuditActorScope` and attaches a single `GxPAuditInterceptor` per `DbContext` composition that resolves the actor from `IAuditActorScope` (`svc:` service accounts for background workers, MassTransit consumers, and seeders) or the verified HTTP caller, failing closed when neither is present. The optional
  `configureOptions(serviceProvider, options)` runs per scope after the provider is set for host-specific options.
- `ApplyStandaloneTenancy()` (`StandaloneTenantModelExtensions`) and `StandaloneTenantIsolationSql`: configure the
  `tenant_id uuid NOT NULL` shadow property across entity types (plus matching non-relational EF Core query filters
  for in-memory test hosts) and emit idempotent schema migration DDL for `ENABLE` / `FORCE ROW LEVEL SECURITY` plus narrow zero-argument `SECURITY DEFINER` pending-work directory functions (`EnablePendingWorkDirectoryFunctionSql`).
- `WithModuleSchema(connectionString, schema)`: scopes a connection to one module schema (search path
  `<schema>,public`, ADR-2447). `ModuleSchemaFor<TContext>()` derives the default name (`CtmsDbContext` is `ctms`).
- `ResolvePostgresConnectionString(...)` and `AddCadencePostgresOptions(...)`: reads `ConnectionStrings:cadence`, then `POSTGRES_CONNECTION_STRING`, and binds `CadencePostgresOptions` with `ValidateDataAnnotations().ValidateOnStart()`.
  There is no fallback in any environment: a missing or whitespace value fails startup with a message naming both keys (ADR-2260).
- `CadenceDesignTimeDbContextFactory<TDbContext>`: abstract `IDesignTimeDbContextFactory<TDbContext>` base class for
  service design-time factories (`dotnet ef` and `Cadence.SchemaDocExporter`). Resolves the connection string
  fail-closed via `ResolveDesignTimeConnectionString(args)` (ADR-2260), scopes Npgsql to the module's schema
  (`ModuleSchemaFor<TDbContext>()` by default or an explicit schema such as `"edc"`, ADR-2447), and invokes a typed
  constructor delegate, with a second constructor overload supplying `DesignTimeFieldEncryptor.Instance` for
  field-encrypting contexts (ADR-2494).
- `ResolveDesignTimeConnectionString(args)`: used by `CadenceDesignTimeDbContextFactory<TDbContext>` (`dotnet ef`). Reads
  `--connection "..."` passed after `--`, then `ConnectionStrings__cadence`, then `POSTGRES_CONNECTION_STRING`, and throws when none is set.
- `AddCadenceMigrations<TContext>()`: applies migrations according to the `Database` configuration section.
- `AddCadenceDurableSigTokenStore<TContext>()` (`Cadence.Database.Signatures`): replaces the process-local e-signature
  `ReplayCache` with `PostgresSigTokenUseStore<TContext>`, which records each used token id in the context's
  `consumed_signature_tokens` table (`ConsumedSignatureTokenConfiguration`), so a token is single use across instances
  and restarts. Every host that maps a `RequireElectronicSignature` route calls it and maps the table with a migration
  ([ADR-2515](../../docs/adr/2026-10-15-step-up-tokens-are-single-use-across-instances-and-restarts.md), #5434).
- `AddCadenceDbContext<TContext>()`: `AddDbContext` plus the compiled EF model when one exists.
- `ExecuteInTransactionAsync(unitOfWork)` and `ExecuteSaveChangesInTransactionAsync(...)` (`CadenceTransactions`): the only way to run an explicit transaction. `ExecuteInTransactionAsync` runs
  the delegate in one transaction inside the context's execution strategy, commits when it returns, and on a transient
  failure clears the change tracker and runs the delegate again; `ExecuteSaveChangesInTransactionAsync` wraps standalone Npgsql `SaveChangesAsync` calls (`ExecutionDbContext`, `CtmsDbContext`) when no ambient transaction is open so `pg_advisory_xact_lock` stays held until commit without clearing pre-staged entries. `BeginTransaction` and `BeginTransactionAsync` are
  banned everywhere else (`BannedSymbols.txt`, ADR-2523).
- `GxPAuditInterceptor`: stamps `CreatedAt`, `CreatedBy`, `ReasonForChange` and `VersionIndex` (21 CFR Part 11), and is
  the only writer of audit entries: one Merkle-chained `AuditLogEntry` per changed entity, one chain per aggregate type
  ([ADR-2446](../../docs/adr/2026-09-29-single-audit-writer-and-one-chain-per-aggregate.md)). Before appending entries in
  `SavingChangesAsync`, it prefetches all distinct modified `EntityName` chain tips in one batched `AsNoTracking()` query
  backed by `AuditLogEntryConfiguration.ConfigureChainIndexes` (`(EntityName ASC, Timestamp DESC, VersionIndex DESC, Id DESC)`
  and `(EntityName, PredecessorHash)`, [ADR-2649](../../docs/adr/2026-11-23-index-gxp-audit-chains-and-prefetch-tip-hashes.md))
  and chains subsequent entries for the same `EntityName` in memory. Audited changes must be saved with `SaveChangesAsync`;
  a synchronous save of them throws.
- `SchemaDocumentation`: renders a DbContext's EF Core model as Markdown (tables, columns, keys, foreign keys, indexes,
  check constraints) without a database. `Cadence.SchemaDocExporter` uses it to generate [docs/schema](../../docs/schema/README.md).
- `AuditActions`: lets application code label the next save with a semantic action, actor and reason; the interceptor
  puts it on the matching entry, or writes an action-only entry when no row changed.

---

## Applying migrations

Each service owns its migrations under `apps/<service>/src/Infrastructure/Persistence/Migrations/` and its own schema
in the shared `cadence` database. The layout and the operations runbook are in
[docs/OPERATIONAL_DATABASE.md](../../docs/OPERATIONAL_DATABASE.md).

| Setting                           | Behaviour                                                                        | Use for                                                                   |
| --------------------------------- | -------------------------------------------------------------------------------- | ------------------------------------------------------------------------- |
| `Database__MigrateOnStartup=true` | applies pending migrations before the web server starts; a failure stops startup | local compose, single-instance environments                               |
| `Database__MigrateOnly=true`      | applies pending migrations, then exits with code 0 (non-zero on failure)         | a deployment job or init container that runs before new replicas roll out |
| neither (default)                 | never touches the schema                                                         | multi-replica production, where the job above owns migrations             |

For DBA review and GxP qualification, generate an idempotent script into `TestResults/migrations/<module>.sql`:

```bash
pnpm cadence migrations script [module|all]   # or bundle / optimize / apply / seed
```

After changing an entity or its configuration, run `pnpm cadence migrations add <module> <MigrationName>` (which scaffolds the migration and formats generated `.cs` files with `dotnet format whitespace` and `dotnet format style`) and `pnpm cadence generate-schema-doc`, then commit `docs/schema`; the `schema-doc` gate in `pnpm cadence check` and CI fails while documentation is out of date, a module has pending model changes, or migration metadata/DDL uniqueness is broken.

`tests/Cadence.UnitTests/Packages/MigrationUnitTests.cs` fails when a standalone service, `intelligence`, or `executionmodule` DbContext model has changes that no migration captures, which would otherwise surface as `PendingModelChangesWarning` at deploy time.

---

## Local Development & Testing

```bash
dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter "FullyQualifiedName~Cadence.UnitTests.Packages"
```

## Standalone Concurrency, Bitemporal Intervals, and Insert-Only Revisions

- `StandaloneTenantModelExtensions` automatically configures `VersionIndex` or a shadow `_version` concurrency token on every tenant-scoped standalone entity.
- `StandaloneConcurrencyTokenInterceptor` advances `int` and `long` concurrency tokens from `OriginalValue + 1` once per committed mutation, and `StandaloneConcurrencyExceptionHandler` maps `DbUpdateConcurrencyException` to HTTP `409` ProblemDetails (`CONCURRENCY_CONFLICT`).
- `StandaloneTemporalSql`, `StandaloneBitemporalModelExtensions`, and `StandaloneInsertOnlySql` install `K-XS-2`-compliant PostgreSQL `tstzrange` + `btree_gist` exclusion constraints (`KT001`), `as_of(valid_at, known_at)` queries, and `enforce_insert_only` triggers (`KA001`) across standalone schemas.
