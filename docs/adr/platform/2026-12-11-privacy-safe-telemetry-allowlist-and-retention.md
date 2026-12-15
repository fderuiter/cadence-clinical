# ADR-PLATFORM-20261211-privacy-safe-telemetry-allowlist-and-retention: Privacy-Safe OpenTelemetry Allowlist, W3C Correlation, and Destination Retention

- **ID:** ADR-PLATFORM-20261211-privacy-safe-telemetry-allowlist-and-retention
- **Date:** 2026-12-11
- **Last-Revised:** 2026-12-15
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261212-unified-kernel-runtime-governance
- **Enforced-By:** tests/Cadence.UnitTests/Packages/TelemetryPrivacyUnitTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelOutboxAndSealingPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Platform requirement `PLAT-FEAT-707` (BC-07 Privacy-Safe Telemetry) and Core NFR `CORE-NFR-709` (supporting GxP operational traceability under `PRD-SYS-001` and tenant/site isolation under `PRD-SYS-004`) require complete OpenTelemetry correlation across synchronous HTTP requests and asynchronous outbox/bus handoffs with zero leakage of PHI, clinical identifiers, tokens, or secrets across traces, logs, metrics, `baggage`, and persisted error summaries. `PLAT-AMB-707` requires an explicit telemetry owner decision defining:

1. The approved attribute allowlists for spans, structured logs/scopes, metric dimensions, and W3C `baggage`.
2. Cross-boundary W3C `traceparent`/`tracestate` correlation rules across the Clinical Kernel transactional outbox, in-process event publisher, background jobs, and MassTransit.
3. Per-destination telemetry retention limits and approved operational purposes.
4. Fail-closed export suppression semantics when privacy validation fails or policy state is unavailable.

## 2. Decision Drivers & Constraints

- **Zero PHI/Secret Egress:** No clinical subject identifier (MRN, subject/patient code, DOB, email, SSN), Bearer/JWT token, API key, or connection string may leave the process boundary in OTLP exports, JSON console logs, or persisted outbox error columns.
- **Defense-in-Depth Without Sidecar Dependency:** Privacy enforcement must run in-process inside `Cadence.Telemetry` so every host (`Cadence.Platform.Host`, `Cadence.Kernel.Host`, and the physically isolated DB-free `Cadence.Beacon.Portal`) inherits identical guarantees automatically.
- **Fail-Closed Export Gate:** If privacy validation fails, throws, or policy configuration is unavailable, export must be suppressed completely rather than falling back to raw export.
- **Additive Contract Evolution (`K-EVT-1`):** Asynchronous W3C trace propagation must be additive on `EventEnvelope` and `kernel.outbox_messages` / `kernel.outbox_quarantine_messages`, preserving forced PostgreSQL Tenant RLS.
- **Authorized Scoped Retrieval:** Operational correlation retrieval (`GET /api/v1/core/telemetry/signals`) must be deny-by-default (`core.telemetry.read`), tenant-scoped via `IGxPScopeGuard`, and never mapped on `Cadence.Beacon.Portal`.

## 3. Options Considered

### Option 1: External OpenTelemetry Collector Sidecar Redaction Only

- **Overview:** Export raw telemetry from hosts and rely on an external OTel Collector transform processor for redaction.
- **Pros:**
  - ✅ Minimal changes inside host libraries.
- **Cons:**
  - ❌ Fails open when collector config drifts or during local/CI/container stdout logging.
  - ❌ Does not protect `kernel.outbox_messages.last_error` or in-process console JSON logs.

### Option 2: Unified In-Process Fail-Closed Privacy Boundary + Additive Kernel W3C Propagation (Selected)

- **Overview:** Enforce startup-validated `CadenceTelemetryPrivacyOptions` (`Telemetry:Privacy`), in-process `Activity`/`LogRecord` sanitizing processors, metric `AddView` dimension allowlisting, `RedactingJsonConsoleFormatter`, fail-closed OTLP exporter decorators (`FailClosedPrivacy*Exporter`), additive W3C `traceparent`/`tracestate` propagation in `Cadence.Kernel`, and an authorized tenant-scoped `ITelemetryCorrelationStore` exposed via `GET /api/v1/core/telemetry/signals` on `Cadence.Platform.Host`.
- **Pros:**
  - ✅ Guarantees zero sensitive-value egress across OTLP traces/logs/metrics, console JSON, `baggage`, and outbox `last_error`.
  - ✅ Enforces fail-closed suppression with an opaque `cadence.telemetry.suppressed_signals` counter.
  - ✅ Automatically covers all hosts including physically isolated `Cadence.Beacon.Portal` without sidecar coupling.
- **Cons:**
  - ❌ Requires explicit allowlist maintenance when introducing new custom telemetry attributes.

## 4. Decision Outcome

- **Chosen Option:** Option 2 — Unified In-Process Fail-Closed Privacy Boundary and Additive Kernel W3C Propagation.
- **Resolution of `PLAT-AMB-707`:**
  - **Approved Attribute Allowlists (`CadenceTelemetryPrivacyOptions`):**
    - _Spans:_ W3C/HTTP/DB/Messaging semantic keys (`http.request.method`, `http.route`, `http.response.status_code`, `url.scheme`, `server.address`, `server.port`, `network.protocol.version`, `error.type`, `otel.status_code`, `otel.status_description`, `messaging.*`, `db.system*`, `db.operation.name`, `db.namespace`, `service.*`, `deployment.environment`) plus opaque Cadence correlation keys (`cadence.tenant_id`, `cadence.correlation_id`, `cadence.causation_id`, `cadence.activity_id`, `cadence.trace_id`, `cadence.span_id`, `cadence.operation_family`, `cadence.signal_kind`, `cadence.event.*`, `cadence.kernel.*`, `cadence.background.job`).
    - _Logs & Scopes:_ `{OriginalFormat}`, `EventId`, `EventName`, `CategoryName`, `TraceId`, `SpanId`, `ParentId`, `ActivityId`, `TraceParent`, `Method`, `Path`, `ServiceName`, `EventType`, `Type`, `StreamKey`, `Attempts`, `NextAttemptAt`, `Reason`, `ErrorSummary`, `OperationFamily`, `CorrelationId`, `CausationId`, `TenantId`, `StatusCode`, `ErrorType`, and approved `cadence.*` correlation keys.
    - _Metric Dimensions:_ `http.request.method`, `http.route`, `http.response.status_code`, `url.scheme`, `error.type`, `network.protocol.version`, `db.system`, `db.system.name`, `messaging.system`, `messaging.operation`, `cadence.signal_type`, `cadence.suppression_reason`, `cadence.operation_family`, `cadence.event.type`.
    - _W3C Baggage:_ Opaque correlation keys only (`cadence.tenant_id`, `cadence.correlation_id`, `cadence.causation_id`, `cadence.operation_family`).
  - **Cross-Boundary W3C Correlation Rules:**
    - `KernelCommandTransaction` captures `Activity.Current?.Id` (`trace_parent`, `varchar(128)`) and `Activity.Current?.TraceStateString` (`trace_state`, `varchar(512)`) onto `EventEnvelope` and `kernel.outbox_messages`.
    - `KernelOutboxRelay`, `InProcessKernelEventPublisher`, and `KernelBackgroundJobs` emit spans on `ActivitySource("Cadence.Kernel")` and restore parent `ActivityContext` via `ActivityContext.TryParse`.
    - `CadenceTelemetryExtensions.AddCadenceTelemetry` registers `.AddSource("MassTransit")` and `.AddSource("Cadence.Kernel")` centrally.
  - **Per-Destination Retention & Purpose Policy:**
    - `otlp_traces`: 30 days — Distributed trace diagnostics and async correlation.
    - `otlp_logs`: 30 days — Structured operational diagnostics.
    - `otlp_metrics`: 90 days — Service-level operational metrics and suppression counters.
    - `console_json`: 14 days — Ephemeral host container diagnostics.
    - `operational_correlation_ring`: 1 day (in-memory bounded ring buffer, 24h `IClock` expiry) — Authorized tenant-scoped operational telemetry retrieval (`core.telemetry.read`).
  - **Fail-Closed Export Gate:** `FailClosedPrivacyActivityExporter`, `FailClosedPrivacyLogExporter`, and `FailClosedPrivacyMetricExporter` validate every outbound signal via `ITelemetryPrivacyValidator`; any policy unavailability, validation failure, or validator exception suppresses export and increments `cadence.telemetry.suppressed_signals` with opaque tags only.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `PLAT-FEAT-707` (4/4) and `CORE-NFR-709` (3/3) with deterministic in-process enforcement and verifiable synthetic marker tests.
- **Negative Impact / Technical Debt:** Non-allowlisted custom span/log attributes and metric tags are stripped by default until explicitly approved in `CadenceTelemetryPrivacyOptions`.
- **Mitigation Strategy:** All allowlist additions are reviewed against this ADR and validated by `TelemetryPrivacyUnitTests`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/telemetry/src/`, `packages/kernel/src/Cadence.Kernel.Abstractions/`, `packages/kernel/src/Cadence.Kernel.Application/`, `packages/kernel/src/Cadence.Kernel.Persistence/`, `platform/host/Cadence.Platform.Host/CoreTelemetryEndpoints.cs`.
- **Verification Plan:** Synthetic PHI/secret marker unit tests (`TelemetryPrivacyUnitTests.cs`), fail-closed suppression counter tests, async W3C outbox/publisher/MassTransit correlation tests, `GET /api/v1/core/telemetry/signals` authorization/tenant-isolation tests, and live PostgreSQL 18 `kernel.outbox_messages` RLS + `trace_parent`/`trace_state` integration tests (`KernelOutboxAndSealingPostgresTests.cs`).
