# eTMF service

Electronic trial master file service. It hosts TMF document ingestion, `Cadence.Storage` (`IStoragePort<byte[]>`) binary persistence and SHA-256 verified streaming, intelligence classification, CRA/Sponsor QC staging and review, study binder export jobs, taxonomy lookup and updates, and signed `SITE_ACTIVATION` completeness webhook notifications to `apps/execution`.

**Status:** a standalone ASP.NET Core 10 scaffold service. Under [ADR-2244](../../docs/adr/2026-09-29-clinical-kernel-modular-monolith-architecture.md) and the [clinical kernel specification](../../docs/kernel/CLINICAL_KERNEL_SPECIFICATION.md) (§12 capability map, §15 roadmap) it becomes an application module over the clinical kernel. The disposition of the scaffold services is tracked in issue #4787.

## Project

- Project: `apps/etmf/src/Cadence.Apps.Etmf.csproj` (assembly `Cadence.Apps.Etmf`).
- `Program.cs`: composition root and route mapping.
- `Domain/`: EF Core entity classes (TMF documents, expected documents, QC transitions, expiration alert state, audit ledger seals, audit log).
  Every timestamp is a `DateTimeOffset`; the ones a writer must supply are `required` with no default, and the project bans `DateTime.Now/UtcNow` (K-TIME-3, #4784), so time comes from `Cadence.Kernel.Time.IClock`.
- `Infrastructure/Persistence/`: `EtmfDbContext`, a design-time `EtmfDbContextFactory`, and `Configurations/` (Fluent API mappings).
- `Infrastructure/Persistence/Migrations/`: `20260924144631_InitialCreate`.

## HTTP surface

- `GET /healthz`, `GET /healthz/live`, `GET /healthz/ready` (anonymous; mapped by `MapCadenceHealthAndStatusEndpoints` and `UseCadenceWebDefaults` in [packages/telemetry](../../packages/telemetry/README.md)). `/healthz/ready` checks `EtmfDbContext`.
- `GET /api/v1/etmf/status` (anonymous status payload).
- `POST /api/v1/etmf/intelligence/classify`, `POST /api/v1/etmf/intelligence/stage-qc`, `GET /api/v1/etmf/intelligence/qc-queue`, `POST /api/v1/etmf/intelligence/qc-review/{doc_id}`: document intelligence classification, QC staging, and 21 CFR Part 11 clinical QC transitions. Clinical QC approvals (`ACCEPT` and `OVERRIDE`) enforce two-person separation of duties (`403 Forbidden` ProblemDetails when the reviewer matches `CreatedBy` or the latest `TECHNICAL_QC` stager, while `REJECT` remains permitted). When site startup artifacts are staged or reviewed, `HttpEtmfCompletenessWebhookPublisher` evaluates `SITE_ACTIVATION` completeness using projected metadata queries over a single database connection lease (excluding binary and JSON payload columns) and posts a gateway-signed `svc:etmf` (`etmf_service`) webhook to `EXECUTION_SERVICE_URL` (`POST /api/v1/execution/webhooks/etmf` for single-site updates, or `POST /api/v1/execution/webhooks/etmf/batch` when a central study document matches a study-level `SITE_ACTIVATION` expectation via its current or pre-override taxonomy; central documents unrelated to `SITE_ACTIVATION` skip site fan-out).
- `GET /api/v1/etmf/documents` (`study_id`, `site_id`, `zone`, `section`, `artifact_code`; returns projected `TmfDocumentSummaryDto` rows without `Content` or JSONB manifests), `GET /api/v1/etmf/documents/{document_id}` (returns `TmfDocumentDetailDto` with classification, signature, and redaction metadata without inline `Content`), `GET /api/v1/etmf/documents/{document_id}/content` (streams stored document bytes with `X-Content-SHA256` integrity verification), `POST /api/v1/etmf/documents/{document_id}/submit-qc` (`DRAFT` -> `TECHNICAL_QC` transition + completeness webhook), `PATCH /api/v1/etmf/documents/{document_id}/taxonomy` (DIA TMF taxonomy update restricted to `DRAFT` and `TECHNICAL_QC` states, returning `409 Conflict` once `APPROVED`, `FILED`, `REJECTED`, or `ARCHIVED` and requiring `etmf_document:transition_clinical_qc` when staged in `TECHNICAL_QC` + completeness webhook), `POST /api/v1/etmf/documents/export`, `GET /api/v1/etmf/export-jobs`, `GET /api/v1/etmf/export-jobs/{job_id}`, `GET /api/v1/etmf/export-jobs/{job_id}/download`, `POST /api/v1/etmf/ingest`, `GET /api/v1/etmf/taxonomy`.
- OpenAPI and the Scalar reference UI are mapped in the Development environment only.
- The gateway forwards `/api/v1/etmf/**` to this service. Compose publishes host port 8003 (container port 8080).

## Security

`Program.cs` calls `AddCadenceSecurity()` and `UseCadenceSecurity()` from [packages/security](../../packages/security/README.md). Every route not marked anonymous requires the gateway-signed caller identity. `GATEWAY_SECRET` (at least 32 characters) is required at startup; see [ADR-2256](../../docs/adr/2026-09-29-fail-closed-gateway-identity-and-signed-caller-authentication.md).

eTMF routes need an `etmf_document` or `etmf_taxonomy` permission (`PermissionMatrix.Etmf.cs`). Exporting a binder needs `etmf_document:export` (sponsor data management, CRAs, monitors, auditors) and a `study_id` the caller is assigned to; document, QC queue, and export-job lists are narrowed to the caller's studies and sites, explicit unassigned `study_id` or `site_id` queries return `403` ProblemDetails (`code: "FORBIDDEN_SCOPE"`), and a document or job outside the caller's scope answers `404` or `403` (`FORBIDDEN_SCOPE`). HTTP intake and taxonomy updates enforce single-segment `Filename` and `Section` validation (`400 Bad Request` on empty segments, path separators, control characters, or `.`/`..`), asynchronous filing consumers sanitize event titles and section codes, and `EtmfExportPackager` confines every exported ZIP entry inside `Zone_XX/Section_YY/` with `Path.GetFullPath` verification and deterministic `Id`-disambiguated names. Audit entries record the signed caller and roles ([ADR-2516](../../docs/adr/2026-10-16-routes-are-denied-unless-they-declare-who-may-call-them.md)).

## Persistence

`AddCadencePostgresDbContext<EtmfDbContext>()` from [packages/database](../../packages/database/README.md) connects to the shared `cadence` database with its search path set to the `etmf` schema ([ADR-2447](../../docs/adr/2026-09-29-module-schemas-via-search-path-and-migration-deployment.md)). The connection string comes from `ConnectionStrings:cadence`, then `POSTGRES_CONNECTION_STRING`; there is no fallback in any environment, and startup fails when neither key is set ([ADR-2260](../../docs/adr/2026-09-29-no-default-credentials-and-fail-closed-secret-resolution.md)). `docker/docker-compose.yml` points it at the compose PostgreSQL and sets `Database__MigrateOnStartup=true`, so the service applies its migrations when it starts. `EtmfExportWorker` recovers pre-existing `QUEUED` jobs once on startup via the narrow `etmf.queued_export_tenant_ids()` directory function (backed by partial index `IX_tmf_export_jobs_queued_tenant_created`) and awaits `EtmfExportQueue` channel wakeups while idle without polling inactive or empty tenants.

QC review and sign-off store their completeness message in `transactional_outbox` with the change they describe. The request then tries to deliver it, and `EtmfCompletenessOutboxDispatcher` delivers whatever is left. Every 5 seconds the dispatcher asks `etmf.pending_completeness_tenant_ids()` which tenants have work and drains each one in a scope bound to that tenant. A worker leases one message at a time (`LeaseExpiresAt`, 2 minutes) and never starts a second delivery for a study that has one in flight. A failed delivery waits for `NextAttemptAt`, from 5 seconds up to 15 minutes, for at most 12 attempts ([ADR-PLATFORM-20261227](../../docs/adr/platform/2026-12-27-lease-etmf-completeness-outbox-messages.md)). Staging, ingest, technical QC submission and taxonomy updates still call Atlas directly without a stored message.

Regulated history is kept: `TmfDocumentQcTransition` and `TmfDocumentExpirationAlertState` rows reference their `TmfDocument` with `ON DELETE RESTRICT`, so deleting a parent that still has history fails instead of erasing it. Retire or soft-delete regulated records; never hard-delete them ([ADR-2258](../../docs/adr/2026-09-29-restrict-cascade-deletes-onto-audit-trails-and-regulated-children.md)).

## Key dependencies

- Project references: `Cadence.Core.Domain`, `Cadence.Kernel.Abstractions`, `Cadence.Security`, `Cadence.Telemetry`, `Cadence.Contracts`, `Cadence.Database`, `Cadence.Storage`.
- Packages: `Microsoft.AspNetCore.OpenApi`, `Scalar.AspNetCore`, `Npgsql.EntityFrameworkCore.PostgreSQL`, `Microsoft.EntityFrameworkCore`, `FluentValidation` (versions in `Directory.Packages.props`).

## Tests

- `tests/Cadence.IntegrationTests/Etmf/EtmfCompletenessOutboxPostgresTests.cs` runs this service on PostgreSQL as `cadence_app` and covers outbox delivery for every tenant, leases, crashes and outages. It needs `CADENCE_TEST_POSTGRES` or `CADENCE_TEST_DOCKER=1`.
- `tests/Cadence.UnitTests/Audit/GxPAuditTrailGenerationTests.cs` checks that `EtmfDbContext` mutations produce hash-chained audit entries: `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter "FullyQualifiedName~Cadence.UnitTests.Audit"` (covers the CTMS, eTMF, quality and FileShare contexts).
- Architecture rules (`tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`) scan this assembly: `dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`.

## Run locally

```bash
export GATEWAY_SECRET="<at least 32 characters>"
export ConnectionStrings__cadence="Host=localhost;Port=5432;Database=cadence;Username=cadence;Password=<password>"
dotnet run --project apps/etmf/src/Cadence.Apps.Etmf.csproj
```

The Aspire AppHost ([apps/apphost](../apphost/README.md)) also starts this service on port 8003, as docker compose does, with a reference to its `cadence` PostgreSQL database; it applies its migrations on start.
