# Cadence Clinical contributor and agent guide

These rules apply to every change. `CLAUDE.md` points here.

## Read in this order

1. [Clinical Kernel specification v0.2](docs/kernel/CLINICAL_KERNEL_SPECIFICATION.md) for clinical semantics and every `K-…` invariant.
2. [Product Taxonomy and Branding ADR](docs/adr/platform/2026-12-01-product-taxonomy-and-branding.md), the [product matrix](docs/product-matrix.md), and the [decision register](docs/adr/README.md) for the approved roadmap, ownership, and active ADRs by product scope.
3. [Domain charters](docs/architecture/INDEX.md) for acceptance evidence and boundary controls.
4. [Contributing](CONTRIBUTING.md), [testing](docs/TESTING.md), [CI](docs/CI.md) and [issue management](docs/ISSUE_MANAGEMENT.md) for exact workflow and qualification details.
5. [Architecture](ARCHITECTURE.md) for the running service inventory and [context](CONTEXT.md) for historical terms. Use the kernel for normative vocabulary.

## Locked 2+8 product map

| Tier       | Product           | Responsibility                                                                                  |
| ---------- | ----------------- | ----------------------------------------------------------------------------------------------- |
| Foundation | Cadence Core      | Canonical USDM protocol, clinical registry and history, tenant/site scope, signatures and audit |
| Foundation | Cadence Workspace | Vue/Vite staff SPA, search, tables, shared clinical drawers and governed proposals              |
| 1          | Cadence Blueprint | Protocol and study design, USDM/DDF compilation, amendment and edit-check regression            |
| 1          | Cadence Folio     | Electronic data capture, eCRF, queries, SDV/SDR and eSource                                     |
| 1          | Cadence Atlas     | Site greenlight, delegation, monitoring and eTMF/eISF                                           |
| 1          | Cadence Beacon    | Consent, participant portal, eCOA/ePRO and re-consent                                           |
| 2          | Cadence Assure    | Critical-to-quality, CAPA, DB lock-readiness and inspection evidence                            |
| 3          | Cadence Allocate  | Randomization, supply and blinding                                                              |
| 3          | Cadence Vigil     | Safety, SAE reconciliation and adjudication                                                     |
| 3          | Cadence Lens      | Labs, reference ranges and imaging                                                              |

Tier 1 receives 85% of delivery capacity, Tier 2 receives 15%, and Tier 3 receives
0%. Tier 3 contracts are frozen and new Tier 3 UI requires Tier 1 external pilot
readiness. The three target Aspire hosts are `Cadence.Platform.Host`,
`Cadence.Workspace.Web`, and the physically isolated public `Cadence.Beacon.Portal`.
Phases 1–3 preserve service locations. Migration to `platform/` and `products/`
starts in Phase 4. Use [DESIGN.md](DESIGN.md) for
the two densities and product accents.

## Clinical truth, authority and perimeter

- Apply K-SCOPE-1 and K-TRUTH-1. Core owns canonical clinical evidence, its
  meaning and provenance. Products own their workflows and use typed kernel IDs.
- Apply K-XS-1 and K-XS-2. Use `Cadence.Kernel.Abstractions` and
  `Cadence.Kernel.Modules`. Keep kernel internals and sibling product persistence
  private. Use public contracts and authorized projections or durable events.
- Use one PostgreSQL schema per product and zero cross-schema SQL joins.
  Enforce tenant/site scope using RLS under the actual runtime role. The dedicated
  `allocate` role and RLS protect treatment arms from Folio, Atlas, Workspace and
  participant roles.
- Deploy Beacon's public edge independently with dedicated identities and a
  narrow participant contract. Recheck scope for each request, including
  retried offline submissions. Treat staff routes as private.
- Resolve caller claims through `CallerScope` and `ClinicalScopeGuard`.
  Register `AddCadenceSecurity` and `UseCadenceSecurity`. Only health,
  status and development API docs may be anonymous. Require `GATEWAY_SECRET`.
- Bind e-signatures to the exact revision, verified signer, intent and timestamp.
  Require verifiable citations and human sign-off before a governed AI action
  writes a clinical record.
- Use the kernel command path and audited transactions for clinical writes.
  Mutations preserve actor, reason and version, check optimistic concurrency,
  and restrict deletion of audited relations. Audit evidence is Merkle chained.
- Escalate any structural conflict with the kernel specification via a pull request and ADR (see [ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary](docs/adr/platform/2026-12-04-folio-ecrf-kernel-module-boundary.md)), not an issue.

## Implementation

- Use C# 15 / .NET 11 with the pinned SDK, xUnit v3, FluentAssertions,
  `.editorconfig`, Central Package Management and warnings as errors.
- Use file-scoped namespaces, file-external usings, `System.*` first,
  blank line between groups and alphabetical order within groups. Keep
  nullable enabled. Document required public members and any suppression.
- Use ASP.NET Core Minimal APIs, grouped `/api/v1/…` endpoints,
  `TypedResults`, response metadata and endpoint filters. Keep Domain independent
  of persistence and HTTP. Application depends on Domain and ports.
- Use `AddCadencePostgresDbContext`, the GxP audit interceptor,
  `IGxPAuditable`, and `AsNoTracking()` for read-only queries. Configure
  `ConnectionStrings:cadence` or `POSTGRES_CONNECTION_STRING` for every environment.
  Use `ExecuteInTransactionAsync` for retry-safe explicit transactions.
- Use `IHttpClientFactory` and transactional MassTransit outbox records where
  the existing cross-service integration calls for messaging.
- Inject `Cadence.Kernel.Time.IClock` for clinical time. Use `FakeClock` in
  tests and `SystemClock.Instance` only where the code tests the real clock.
  The date/time property bans in `BannedSymbols.txt` apply solution-wide.
- Use shared `Cadence.Testing` repositories, clocks, identity and golden-master
  helpers. Attach `[KernelRule("K-…")]` to every test proving a K-rule.
- Tag only the requirement a test proves, using `[GxPRequirement]` or
  an XML `@req:` line on the method. Verify the ID in the [PRD](docs/SDLC/01_Product_Requirements_Document_PRD.md).
  `PRD-SYS-053` belongs only on the agent hook tests.
- Keep Python and Neo4j retired. Document accepted decisions and affected
  services in the same change. Keep generated qualification snapshots under the
  integration owner's workflow.
- Follow the [Frontend Constitution](docs/architecture/frontend-constitution.md)
  (`ADR-FRONTEND-20261201-vue-frontend-constitution`) for Vue 3, state ownership,
  `Clinical*` primitives, `gen:*` scaffolding, and ratchet-first CI gates.

## Build and verify

| Check                                        | Command                                                                                                                                                        |
| -------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Solution                                     | `dotnet build Cadence.slnx`                                                                                                                                    |
| Module architecture and ADR governance tests | `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj`                                                                                             |
| Existing architecture tests                  | `dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`                                                                                 |
| .NET unit tests                              | `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj`                                                                                                 |
| Kernel consumer tests                        | `dotnet test packages/kernel/consumer-tests/Cadence.Kernel.ConsumerTests/Cadence.Kernel.ConsumerTests.csproj`                                                  |
| Fast and integration suites                  | `pnpm cadence test --fast`, `pnpm cadence test --integration`, `bash scripts/run-postgres-test-shard.sh <integration-0\|1\|2\|e2e> TestResults/gxp`            |
| Frontend                                     | `pnpm build`, `pnpm typecheck`, `pnpm lint`, `pnpm test`                                                                                                       |
| Real browser journeys                        | `pnpm --filter subject-portal test:e2e`, `pnpm --filter web test:e2e`, `pnpm --filter web test:e2e:workflows`                                                  |
| Traceability                                 | `pnpm cadence check rtm`, `pnpm cadence gxp sync` after any requirement tag change                                                                             |
| Quality gates and local CI                   | `pnpm cadence check`, `pnpm cadence ci`                                                                                                                        |
| Migrations                                   | `pnpm cadence migrations add <module> <MigrationName>`, `pnpm cadence migrations verify [module\|all]`, `pnpm cadence generate-schema-doc` after model changes |
| Docs and ADRs                                | `pnpm docs:build` (local full checks; CI uses `pnpm docs:build:ci`), `pnpm cadence generate-doc-index`, `pnpm cadence check adrs`                              |

For ADR changes, preserve IDs, paths and original dates. Use the [template](docs/adr/TEMPLATE.md),
update both ends of supersession edges, and validate with `node scripts/generate-adr-register.mjs --dry-run` (derived `docs/adr/README.md` and `docs/adr/adr-registry.json` are synced post-merge by `.github/workflows/repo-sync.yml`).

Use `CADENCE_TEST_POSTGRES=<connection string>` or `CADENCE_TEST_DOCKER=1`
for actual PostgreSQL coverage. Add `CADENCE_TEST_BROWSER=1` for the integration
browser correction test. Keep skipped coverage visible and unqualified.
GxP sync writes a preview to `TestResults/gxp/preview/`. Generated RTM and
IQ/OQ/PQ report changes are reserved for the integration owner.

Use the parity comparison rubric (`docs/clean-room-baseline/03-master-spec/06-parity-comparison-rubric.md`)
for Stage C baseline comparison and the [parity audit procedure](docs/parity/AUDIT-PROCEDURE.md)
for dispositions, priority scoring and Stage D evidence. The generated
[parity scorecard](docs/parity/README.md) ranks the current candidates.

## Working from issues and Stitch

- Planned work lives in Linear (team `CAD`); GitHub Issues are for public reports
  only. Put the Linear key in every PR title or description that implements
  planned work: `Fixes CAD-<number>` when the merge meets its acceptance criteria;
  `Refs CAD-<number>` for contributing work. If no key applies or filing is blocked,
  explain why. A merge moves the ticket to In Review, never Done; only the maintainer
  moves it to Done. New GitHub issues create synced CAD tickets, but CAD tickets never
  create GitHub issues, so do not file a GitHub issue as a substitute and keep internal
  details off synced pairs. Blocking review findings go to CAD Triage and acceptance
  receipts live in Linear, never on a public PR. See
  [issue management](docs/ISSUE_MANAGEMENT.md). The parity ledger, not a Linear
  status, decides when a requirement is done.
- Check current code, recent PRs and the applicable roadmap gate before proposing
  scope, ownership or closure. Use canonical labels, horizon caps and readiness
  criteria. Prefer existing owners, native dependencies and native sub-issues.
- Preserve source and comment evidence before consolidation. Record the
  executed revision, environment and tests for a closure. Keep raw ideas in
  Discussions and unresolved dependency gates visible.
- Keep Stitch suggestions in `CREATE_SUGGESTIONS`, preserve the five calibrated
  v2 tracks, and leave local Stitch scratch files outside this repository.
- Cloud-VM Pre-PR Checklist: work from the Loop-Mapped Next-Up Queue in
  `docs/parity/README.md`, update only the relevant shard(s) under
  `docs/parity/ledger/<product>.json`, `docs/parity/amb-disposition/<product>.json`, or `docs/env/<domain>.json`,
  run `dotnet build Cadence.slnx`, architecture tests, `--dry-run` for `scripts/generate-parity-views.mjs`,
  `scripts/generate-adr-register.mjs`, and `scripts/generate-env-registry.mjs` (never commit derived
  `docs/parity/*.md`, `docs/adr/{README.md,adr-registry.json}`, `docs/ENVIRONMENT_VARIABLES.md`, or `.env.example`;
  `.github/workflows/repo-sync.yml` regenerates them post-merge on `main`), `pnpm -r typecheck`,
  `pnpm frontend:policy`, and `pnpm frontend:bundle`, and never add `[Fact(Skip=...)]`
  on `CADENCE_TEST_POSTGRES` tests when local Docker is absent.
