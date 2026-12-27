# Core Platform & Execution Engine ADRs (`platform`)

Architectural Decision Record inventory for **1. Core Platform & Execution Engine**. Use the [decision register](../README.md) for active decisions by product scope.

- [ADR Hub](../index.md) · [ADR Template](../TEMPLATE.md) · [Frozen Legacy Decisions](../legacy-index.md#1-core-platform--execution-engine)
- Scaffold a new decision in this shard with `pnpm cadence scaffold adr --domain platform "<title>"`.
- Entries below use `# ADR-PLATFORM-YYYYMMDD-<slug>: <title>` and are sorted alphabetically by filename.

## Decisions

- [ADR-PLATFORM-20261201-non-commercial-capability-dispositions: Non-Commercial Capability Dispositions](2026-12-01-non-commercial-capability-dispositions.md) (2026-12-01)
- [ADR-PLATFORM-20261201-product-taxonomy-and-branding: Product Taxonomy and Branding](2026-12-01-product-taxonomy-and-branding.md) (2026-12-01)
- [ADR-PLATFORM-20261202-gxp-product-audited-write-transaction: GxP Product Audited Write Transaction](2026-12-02-gxp-product-audited-write-transaction.md) (2026-12-02)
- [ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary: Folio eCRF Kernel Module Boundary](2026-12-04-folio-ecrf-kernel-module-boundary.md) (2026-12-04)
- [ADR-PLATFORM-20261207-dotnet-11-platform-upgrade: .NET 11 Platform Upgrade](2026-12-07-dotnet-11-platform-upgrade.md) (2026-12-07)
- [ADR-PLATFORM-20261209-beacon-portal-view-capabilities-and-reporting-scope: Beacon Portal Capability Views and Tier 1 Operational Reporting Boundary](2026-12-09-beacon-portal-view-capabilities-and-reporting-scope.md) (2026-12-09)
- [ADR-PLATFORM-20261209-consent-disclosure-audit-and-subscription-activation-governance: Consent Disclosure Decision Auditing and Subscription Activation Governance](2026-12-09-consent-disclosure-audit-and-subscription-activation-governance.md) (2026-12-09)
- [ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization: Cross-Tenant Delegation and Deferred Workload Reauthorization](2026-12-09-cross-tenant-delegation-and-deferred-workload-reauthorization.md) (2026-12-09)
- [ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface: Canonical Folio EDC Surface and Retirement of In-Memory `/api/v1/folio/*` Core EDC Stubs](2026-12-09-folio-ecrf-canonical-edc-surface.md) (2026-12-09)
- [ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier: Per-Schema Typed Merkle Audit, Advisory-Locked Chain Serialization, and Multi-Schema Durable Verification](2026-12-10-per-schema-typed-merkle-audit-and-multi-schema-verifier.md) (2026-12-10)
- [ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation: Unified Write-Authority Transaction Port and Self-Registered Multi-Schema Recovery Reconciliation](2026-12-11-multi-schema-write-authority-and-recovery-reconciliation.md) (2026-12-11)
- [ADR-PLATFORM-20261211-privacy-safe-telemetry-allowlist-and-retention: Privacy-Safe OpenTelemetry Allowlist, W3C Correlation, and Destination Retention](2026-12-11-privacy-safe-telemetry-allowlist-and-retention.md) (2026-12-11)
- [ADR-PLATFORM-20261212-unified-kernel-runtime-governance: Unified Kernel Runtime Governance Ports and Composable Host Middleware](2026-12-12-unified-kernel-runtime-governance.md) (2026-12-12)
- [ADR-PLATFORM-20261215-durable-product-write-receipts-and-recovery-gate: Durable Kernel Product Write-Receipt Ledger and End-to-End Host + CLI Recovery Gate](2026-12-15-durable-product-write-receipts-and-recovery-gate.md) (2026-12-15)
- [ADR-PLATFORM-20261216-partition-platform-openapi-per-product-and-dynamic-aggregation: Partition Platform.Host OpenAPI Per Product and Retire Committed Aggregate Spec](2026-12-16-partition-platform-openapi-per-product-and-dynamic-aggregation.md) (2026-12-16)
- [ADR-PLATFORM-20261217-wave1-legacy-shell-retirement-and-canonical-topology-catalog: Wave 1 Retirement of Zero-Route Legacy Shells and 2+8-First Canonical Topology Catalog](2026-12-17-wave1-legacy-shell-retirement-and-canonical-topology-catalog.md) (2026-12-17)
- [ADR-PLATFORM-20261218-partition-kernel-openapi-by-bounded-context: Partition Cadence.Kernel.Host OpenAPI, Exporter, Gateway, and Web Clients by Kernel Bounded Context](2026-12-18-partition-kernel-openapi-by-bounded-context.md) (2026-12-18)
- [ADR-PLATFORM-20261220-blueprint-immutable-compilation-artifacts-and-kernel-promotion: Blueprint Immutable Compilation Artifacts and Part 11 Kernel Promotion Bridge](2026-12-20-blueprint-immutable-compilation-artifacts-and-kernel-promotion.md) (2026-12-20)
- [ADR-PLATFORM-20261220-blueprint-terminology-registration-lifecycle: Blueprint Terminology Staging and Authoritative Core Kernel Registration Lifecycle](2026-12-20-blueprint-terminology-registration-lifecycle.md) (2026-12-20)
- [ADR-PLATFORM-20261220-worm-audit-checkpoint-custody-and-multi-schema-sealing: Independent S3/WORM Audit Checkpoint Custody, Cryptographic Seal Verification, and Decoupled Multi-Schema Sealing](2026-12-20-worm-audit-checkpoint-custody-and-multi-schema-sealing.md) (2026-12-20)
- [ADR-PLATFORM-20261227-lease-etmf-completeness-outbox-messages: Find Pending eTMF Completeness Messages Under Row-Level Security and Lease Them to One Worker](2026-12-27-lease-etmf-completeness-outbox-messages.md) (2026-12-27)
