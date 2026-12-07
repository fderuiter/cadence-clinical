# Database Layout and Migrations Runbook

How Cadence persistence modules store data in PostgreSQL, how schema changes reach an environment, and what to do when
they fail. The decisions behind it are [ADR-2247](adr/2026-09-29-clinical-kernel-single-database-schema-and-architecture-sentinel-hardening.md)
(one database, schema per module), [ADR-2447](adr/2026-09-29-module-schemas-via-search-path-and-migration-deployment.md)
(how the schemas and migrations are applied), and [ADR-2536](adr/2026-11-22-unify-18-module-migrations-and-strip-schema-doc-counts.md)
(unified 18-module migration tooling, fail-closed migration verification, and count-free schema documentation).
The persistence stack is EF Core 11 with Npgsql 11 on .NET 11 ([ADR-PLATFORM-20261207-dotnet-11-platform-upgrade](adr/platform/2026-12-07-dotnet-11-platform-upgrade.md)):
raw SQL goes through `ExecuteSql`/`ExecuteSqlAsync` and `FromSql` (interpolated values become parameters), and the
upgrade changed no model, so every module reports no pending model changes and no migration was added.

## Layout

Every host and module connects to the same database, `cadence`, through `ConnectionStrings__cadence` (or the legacy
`POSTGRES_CONNECTION_STRING`; see [ENVIRONMENT_VARIABLES.md](ENVIRONMENT_VARIABLES.md)). Each of the 18 persistence
modules (`PersistenceModuleCatalog.All`) owns its own PostgreSQL schema and EF Core migrations history table:

<!-- database-module-schemas:begin (generated from docs/schema/README.md and PersistenceModuleCatalog.cs by `pnpm cadence generate-cli-docs`; do not edit) -->

| Module                                       | Host                         | Schema          | DbContext                  | Project                                                                            |
| -------------------------------------------- | ---------------------------- | --------------- | -------------------------- | ---------------------------------------------------------------------------------- |
| [allocate](schema/allocate.md)               | `allocate`                   | `allocate`      | `AllocateDbContext`        | `products/allocate/Cadence.Products.Allocate/Cadence.Products.Allocate.csproj`     |
| [atlas](schema/atlas.md)                     | `atlas`                      | `atlas`         | `AtlasDbContext`           | `products/atlas/Cadence.Products.Atlas/Cadence.Products.Atlas.csproj`              |
| [beacon](schema/beacon.md)                   | `beacon`                     | `beacon`        | `BeaconDbContext`          | `products/beacon/Cadence.Products.Beacon/Cadence.Products.Beacon.csproj`           |
| [ctms](schema/ctms.md)                       | `ctms`                       | `ctms`          | `CtmsDbContext`            | `apps/ctms/src/Cadence.Apps.Ctms.csproj`                                           |
| [econsent](schema/econsent.md)               | `econsent`                   | `econsent`      | `EconsentDbContext`        | `apps/econsent/src/Cadence.Apps.Econsent.csproj`                                   |
| [eisf](schema/eisf.md)                       | `eisf`                       | `eisf`          | `EisfDbContext`            | `apps/eisf/src/Cadence.Apps.Eisf.csproj`                                           |
| [etmf](schema/etmf.md)                       | `etmf`                       | `etmf`          | `EtmfDbContext`            | `apps/etmf/src/Cadence.Apps.Etmf.csproj`                                           |
| [executionmodule](schema/executionmodule.md) | `kernel` (`apps/kernel-api`) | `execution`     | `ExecutionModuleDbContext` | `products/folio/Cadence.Products.Folio.Ecrf/Cadence.Products.Folio.Ecrf.csproj`    |
| [fileshare](schema/fileshare.md)             | `fileshare`                  | `fileshare`     | `FileshareDbContext`       | `apps/fileshare/src/Cadence.Apps.Fileshare.csproj`                                 |
| [folio](schema/folio.md)                     | `folio`                      | `folio`         | `FolioDbContext`           | `products/folio/Cadence.Products.Folio/Cadence.Products.Folio.csproj`              |
| [imaging](schema/imaging.md)                 | `imaging`                    | `imaging`       | `ImagingDbContext`         | `apps/imaging/src/Cadence.Apps.Imaging.csproj`                                     |
| [intelligence](schema/intelligence.md)       | `kernel` (`apps/kernel-api`) | `intelligence`  | `IntelligenceDbContext`    | `apps/intelligence/src/Cadence.Modules.Intelligence.csproj`                        |
| [interop](schema/interop.md)                 | `interop`                    | `interop`       | `InteropDbContext`         | `apps/interop/src/Cadence.Apps.Interop.csproj`                                     |
| [kernel](schema/kernel.md)                   | `kernel` (`apps/kernel-api`) | `kernel`        | `KernelDbContext`          | `packages/kernel/src/Cadence.Kernel.Persistence/Cadence.Kernel.Persistence.csproj` |
| [knowledge](schema/knowledge.md)             | `knowledge`                  | `knowledge`     | `KnowledgeDbContext`       | `apps/knowledge/src/Cadence.Apps.Knowledge.csproj`                                 |
| [lens](schema/lens.md)                       | `lens`                       | `lens`          | `LensDbContext`            | `products/lens/Cadence.Products.Lens/Cadence.Products.Lens.csproj`                 |
| [notifications](schema/notifications.md)     | `notifications`              | `notifications` | `NotificationsDbContext`   | `apps/notifications/src/Cadence.Apps.Notifications.csproj`                         |
| [org](schema/org.md)                         | `org`                        | `org`           | `OrgDbContext`             | `apps/org/src/Cadence.Apps.Org.csproj`                                             |
| [payments](schema/payments.md)               | `payments`                   | `payments`      | `PaymentsDbContext`        | `apps/payments/src/Cadence.Apps.Payments.csproj`                                   |
| [quality](schema/quality.md)                 | `quality`                    | `quality`       | `QualityDbContext`         | `apps/quality/src/Cadence.Apps.Quality.csproj`                                     |
| [safety](schema/safety.md)                   | `safety`                     | `safety`        | `SafetyDbContext`          | `apps/safety/src/Cadence.Apps.Safety.csproj`                                       |
| [tickets](schema/tickets.md)                 | `tickets`                    | `tickets`       | `TicketsDbContext`         | `apps/tickets/src/Cadence.Apps.Tickets.csproj`                                     |
| [vigil](schema/vigil.md)                     | `vigil`                      | `vigil`         | `VigilDbContext`           | `products/vigil/Cadence.Products.Vigil/Cadence.Products.Vigil.csproj`              |

<!-- database-module-schemas:end -->

`kernel` (`KernelDbContext`, plus `identity_vault` sealed privacy tables) and the two host-mounted kernel modules
(`intelligence` and `executionmodule`) qualify their tables explicitly and run inside `apps/kernel-api`. Standalone
services apply their schema by setting the connection's search path to `<schema>,public`
(`CadenceDatabaseExtensions.WithModuleSchema`), so services and `dotnet ef` never need schema-qualified SQL. `public`
holds only PostgreSQL extensions. When you query a standalone service schema by hand, set the search path yourself:
`SET search_path TO ctms, public;`.

### Phase 4–5B Modular Monolith Spine & Product Modules

Alongside the standalone service modules in `PersistenceModuleCatalog.All` above, the consolidated composition host
`Cadence.Platform.Host` (`platform/host/Cadence.Platform.Host.csproj`) and the physically isolated public participant
edge `Cadence.Beacon.Portal` (`products/beacon/portal/Cadence.Beacon.Portal.csproj`) host product modules inheriting
`GxPModuleDbContext` (`platform/core/Cadence.Core.GxP`):

| Product   | Host(s)                                           | Schema      | DbContext            | Project                                                                           |
| --------- | ------------------------------------------------- | ----------- | -------------------- | --------------------------------------------------------------------------------- |
| Blueprint | `Cadence.Platform.Host`                           | `blueprint` | `BlueprintDbContext` | `products/blueprint/Cadence.Products.Blueprint/Cadence.Products.Blueprint.csproj` |
| Atlas     | `Cadence.Platform.Host`                           | `atlas`     | `AtlasDbContext`     | `products/atlas/Cadence.Products.Atlas/Cadence.Products.Atlas.csproj`             |
| Beacon    | `Cadence.Platform.Host` / `Cadence.Beacon.Portal` | `beacon`    | `BeaconDbContext`    | `products/beacon/Cadence.Products.Beacon/Cadence.Products.Beacon.csproj`          |
| Assure    | `Cadence.Platform.Host`                           | `assure`    | `AssureDbContext`    | `products/assure/Cadence.Products.Assure/Cadence.Products.Assure.csproj`          |
| Folio     | `Cadence.Platform.Host`                           | `folio`     | `FolioDbContext`     | `products/folio/Cadence.Products.Folio/Cadence.Products.Folio.csproj`             |
| Allocate  | `Cadence.Platform.Host`                           | `allocate`  | `AllocateDbContext`  | `products/allocate/Cadence.Products.Allocate/Cadence.Products.Allocate.csproj`    |
| Lens      | `Cadence.Platform.Host`                           | `lens`      | `LensDbContext`      | `products/lens/Cadence.Products.Lens/Cadence.Products.Lens.csproj`                |
| Vigil     | `Cadence.Platform.Host`                           | `vigil`     | `VigilDbContext`     | `products/vigil/Cadence.Products.Vigil/Cadence.Products.Vigil.csproj`             |

All 8 product modules are composed in `Cadence.Platform.Host`. Lens and Vigil are Tier 3 Contract Freeze modules with
no UI; Lens and Vigil also appear in `PersistenceModuleCatalog.All` so migrations and schema docs verify them. Product
writes go through `Cadence.Database.GxPProductWriteTransaction`
(ADR-PLATFORM-20261202-gxp-product-audited-write-transaction). Phase 5C-1 moved the eCRF kernel module (`execution`
schema) into `products/folio/Cadence.Products.Folio.Ecrf/`, and Phase 5C-2 retired `apps/execution/` into the canonical
product modules above.

Each product schema enforces forced PostgreSQL Row-Level Security (`GxPTenantRlsSql.EnableForTenantColumn`)
across its `audit_log_entries` and domain tables, forbids cross-schema SQL joins, and binds writes through
`Cadence.Core.GxP` (`IGxPCommandDispatcher` and `IGxPMerkleAuditService`).

For `Allocate` (`allocate` schema), migrations additionally provision the dedicated `cadence_allocate_role` PostgreSQL
blinding role (`NOSUPERUSER NOBYPASSRLS`) and attach a `RESTRICTIVE` RLS barrier (`allocate_blinding_role_barrier`)
requiring both `cadence.tenant_id` and `cadence.blinding_scope = 'allocate'`, denying access (`42501`) to treatment
arms, allocations, and unblinding events from Folio, Atlas, Beacon, Assure, Workspace, and Platform roles.

## Applying migrations

| Environment                    | Setting                                                                                                    | What happens                                                                              |
| ------------------------------ | ---------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| Local compose, single instance | `Database__MigrateOnStartup=true`                                                                          | The service migrates before its web server starts; if migration fails, it does not start. |
| Multi-replica deployment       | `Database__MigrateOnly=true` on a one-off job or init container, before the rollout; unset on the replicas | The job migrates and exits 0 (non-zero on failure). Replicas never change the schema.     |
| Regulated release              | neither; a DBA applies a reviewed script                                                                   | See "Idempotent scripts" below.                                                           |

A migrate-only job runs the normal service image with the same connection string and secrets as the service.
Services refuse to start without their required settings (`GATEWAY_SECRET`, `AUDIT_LOG_SECRET_KEY` and, for
execution, `DemographicsEncryption__KeyBase64`, `RANDOMIZATION_ALLOCATION_KEY` and `CGT_BARCODE_HMAC_KEY`; see
[ENVIRONMENT_VARIABLES.md](ENVIRONMENT_VARIABLES.md)):

```bash
docker run --rm \
  -e ConnectionStrings__cadence="Host=db;Database=cadence;Username=...;Password=..." \
  -e GATEWAY_SECRET=... \
  -e AUDIT_LOG_SECRET_KEY=... \
  -e Database__MigrateOnly=true \
  cadence/ctms:<version>
```

Readiness (`/healthz/ready`) fails while the database is unreachable, so orchestrators hold traffic until the
database is back.

## Idempotent scripts, bundles, compiled models, and CLI apply/seed

```bash
pnpm cadence migrations script [module|all]     # writes TestResults/migrations/<module>.sql
pnpm cadence migrations bundle [module|all]     # writes TestResults/migrations/<module>_migration_bundle
pnpm cadence migrations optimize [module|all]   # writes CompiledModels/ per module (skips execution)
pnpm cadence migrations apply [module|all]      # creates missing SearchPath schemas and migrates via Cadence.DatabaseMigrator
pnpm cadence migrations seed [module|all]       # runs CLI seeders (execution; cites DevelopmentTenantBootstrap.cs for kernel)
```

Generated SQL review artifacts and migration bundles are written to `TestResults/migrations/` (gitignored) rather than checked
into `Migrations/`. Standalone service scripts are unqualified; run them with `SET search_path TO <schema>, public;`
after `CREATE SCHEMA IF NOT EXISTS <schema>;`. `pnpm cadence migrations apply [module|all]` delegates to `Cadence.DatabaseMigrator` so any missing `SearchPath` schema is pre-created before EF Core applies migrations, keeping `public` empty.

## Adding and verifying migrations

```bash
pnpm cadence migrations add <module> <MigrationName>
pnpm cadence migrations list [module|all]
pnpm cadence migrations verify [module|all]
```

`pnpm cadence migrations add` automatically runs scoped `dotnet format whitespace` and `dotnet format style` over newly generated or updated `.cs` files in the target `Migrations/` directory so file-scoped namespaces satisfy `.editorconfig` immediately.

`pnpm cadence migrations verify` (and `pnpm cadence check schema-doc`) runs `Cadence.SchemaDocExporter` across all 18
persistence modules without opening a database connection, failing closed when:

- any `DbContext` reports `HasPendingModelChanges() == true` against its `*ModelSnapshot`;
- any migration lacks `[DbContext]`, `[Migration]`, `BuildTargetModel`, or its companion `.Designer.cs` file;
- two migrations in a module duplicate a `CreateTable` or `AddColumn` target.

`tests/Cadence.UnitTests/Packages/MigrationUnitTests.cs` and `tests/Cadence.UnitTests/Kernel/KernelDbContextModelTests.cs`
enforce the same `HasPendingModelChanges()` parity in the fast unit test suite across standalone services, `kernel`,
`intelligence`, and `executionmodule`. Never hand-edit a generated migration without keeping its `.Designer.cs` and
`*ModelSnapshot.cs` in sync, and never create another module's tables; each module owns only its schema.

Then run `pnpm cadence generate-schema-doc` and commit the updated [docs/schema](schema/README.md) pages, which describe
every table, column, key, index, and check constraint per module without volatile table or column count matrices.

## Troubleshooting

| Symptom                                                         | Cause                                                                     | Fix                                                                       |
| --------------------------------------------------------------- | ------------------------------------------------------------------------- | ------------------------------------------------------------------------- |
| `PendingModelChangesWarning` at startup or `schema-doc` failure | Model changed without a migration                                         | Run `pnpm cadence migrations add <module> <MigrationName>`                |
| `missing its '*.Designer.cs' companion`                         | Hand-authored migration committed without EF Core `.Designer.cs` metadata | Scaffold via `pnpm cadence migrations add` so `.Designer.cs` is generated |
| `duplicates CreateTable` / `duplicates AddColumn`               | Parallel branches added migrations creating the same table or column      | Re-scaffold the later branch's migration on top of the merged snapshot    |
| `relation ... already exists`                                   | A local database created before ADR-2447 has tables in `public`           | Drop and recreate the local database (`docker compose down -v`)           |
| Service exits with `No PostgreSQL connection string configured` | Neither `ConnectionStrings__cadence` nor `POSTGRES_CONNECTION_STRING` set | Set `ConnectionStrings__cadence`                                          |
| `/healthz/ready` returns 503                                    | Database unreachable or credentials wrong                                 | Check connectivity from the service's network                             |
