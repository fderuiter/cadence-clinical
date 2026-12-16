# ADR-COMPLIANCE-20261216-workspace-audit-evidence-signature-receipts-and-signing-convergence: Workspace Audit Evidence Reconstruction, Core Signature Receipts, and Part 11 Signing Convergence

- **ID:** ADR-COMPLIANCE-20261216-workspace-audit-evidence-signature-receipts-and-signing-convergence
- **Date:** 2026-12-16
- **Last-Revised:** 2026-12-16
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Core, Workspace, Assure
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2515, ADR-2449, ADR-FRONTEND-20261209-clinical-signature-modal-part11-attestation-contract
- **Enforced-By:** tests/Cadence.UnitTests/Audit/GxPSignatureReceiptStoreListTests.cs, tests/Cadence.IntegrationTests/Core/CoreSignatureReceiptEndpointsIntegrationTests.cs, tests/Cadence.IntegrationTests/Database/CoreSignatureReceiptPostgresTests.cs, apps/web/tests/views/AuditorView.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, parity ambiguity `WORK-AMB-705` identified a shared audit and electronic signature delta across Workspace, Core, and Assure:

1. **Quarantined Audit Read Path:** The Assure Regulatory Auditor workspace (`AuditorView.vue` / `auditor.ts`) previously read audit rows from demo-only `GET /api/v1/etmf/audit-logs` and cached clinical audit events inside Pinia (`useAuditorStore`), rather than querying the live, hash-chained `GET /api/v1/kernel/evidence/audit` endpoint managed via TanStack Query.
2. **Missing Core Signature-Receipt Inspection & Verification API:** Core persisted durable 21 CFR Part 11 electronic signature receipts in `core.electronic_signature_receipts`, but lacked a bounded, tenant-scoped HTTP read and cryptographic verification surface for regulators and auditors to correlate audit trail entries with immutable signature receipts and verify keyed HMAC-SHA256 integrity.
3. **Incomplete Per-Schema Tamper Diagnostics:** `GET /api/v1/core/audit/integrity` already verified all 10 PostgreSQL audit schemas (`kernel`, `core`, `assure`, `atlas`, `beacon`, `blueprint`, `folio`, `allocate`, `lens`, `vigil`) and returned per-schema `schema_results`, but the frontend auditor views did not surface per-schema verification status, entry counts, Merkle roots, or failing sequence diagnostics.
4. **Fragmented Signing Convergence:** `AuditorExportModal.vue` accepted raw `X-Sig-Token` inputs and hardcoded a placeholder signer display name, `AssureLiveQualityWorkbench.vue` passed legacy props (`:meaning`, `@close`, `@signed`) to `SignatureCaptureModal`, and `AuditView.vue` still targeted the quarantined demo endpoint `POST /api/v1/etmf/documents/{id}/sign-off`.

## 2. Decision Drivers & Constraints

- **21 CFR Part 11 & ICH E6(R3) ALCOA+:** Every clinical audit record and electronic signature receipt must be attributable, legible, contemporaneous, original, accurate, complete, and permanently linked to the exact approved record revision with UTC + explicit IANA timezone display.
- **2+8 Schema Boundary Isolation:** Core (`core.electronic_signature_receipts`) and Kernel (`kernel.audit_entries`) must remain strictly decoupled at the SQL layer—zero cross-schema SQL joins. Correlation happens in memory at the application/query layer.
- **Blinding Protection:** Signature receipt queries must never disclose blinded randomization metadata (`allocate`, `TreatmentArm`, `RandomizationScheme`) to unprivileged or blinded callers.
- **Zero Clinical Server State in Pinia:** All clinical audit evidence, integrity verification, and signature receipt data must be fetched and cached exclusively through TanStack Query, with Pinia restricted to ephemeral UI filter and modal state.
- **Single Part 11 Signing Contract:** All live Workspace and Assure signing surfaces must converge on `ClinicalSignatureModal` (`SignatureCaptureModal`) with explicit `Part11AttestationContext` from `buildWorkspaceAttestation()`.

## 3. Options Considered

### Option 1: Cross-Schema SQL View Joining Kernel Audit Entries and Core Signature Receipts

- **Overview:** Create a PostgreSQL view joining `kernel.audit_entries` and `core.electronic_signature_receipts` behind a single endpoint.
- **Pros:**
  - Single HTTP round-trip for the auditor table.
- **Cons:**
  - Violates the 2+8 schema-isolation invariant (cross-schema SQL join between `kernel` and `core`).
  - Couples Kernel evidence retention and Core receipt cryptographic verification lifecycles.

### Option 2: Dedicated Core Signature-Receipt Read/Verify API + In-Memory Correlation + Signing Convergence (Selected)

- **Overview:** Extend `IGxPSignatureReceiptStore` with bounded tenant-scoped `ListAsync(...)` over `core.electronic_signature_receipts`, expose `GET /api/v1/core/signatures/receipts` and `GET /api/v1/core/signatures/receipts/{signatureId}/verify` gated by `core.audit.verify`, wire the Auditor workspace to live `GET /api/v1/kernel/evidence/audit` + Core signature receipts via TanStack Query with in-memory correlation and 23-column ALCOA+ export, render per-schema `schema_results` tamper diagnostics, and converge all signing modals onto `ClinicalSignatureModal` with `Part11AttestationContext`.
- **Pros:**
  - Preserves strict 2+8 schema isolation with zero cross-schema SQL joins and zero database migrations.
  - Enforces tenant scoping, `core.audit.verify` authorization, limit bounds (`<= 200`), date-range validation, blinding exclusion, and keyed HMAC-SHA256 verification on every read.
  - Eliminates all quarantined demo audit/signing paths and unifies Part 11 attestation across Assure and Workspace.
- **Cons:**
  - Requires two parallel TanStack Query requests (`kernel/evidence/audit` and `core/signatures/receipts`) correlated in memory on the client.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 satisfies `WORK-NFR-709` (8/8 assertions) and `WORK-NFR-710` (6/6 assertions) and resolves `WORK-AMB-705` while preserving all 2+8 architectural boundaries, blinding invariants, and GxP immutability rules.

### Binding Policy Decisions

1. **Statutory-Scope Audit & Signature Retention:** Kernel audit entries (`kernel.audit_entries`) and Core electronic signature receipts (`core.electronic_signature_receipts`) are append-only, immutable records retained for the full regulatory retention period and protected by keyed HMAC-SHA256 / SHA-256 hash chains and RFC 6962 Merkle roots across all 10 schemas.
2. **Core Signature Receipt Contract:** `GET /api/v1/core/signatures/receipts` and `GET /api/v1/core/signatures/receipts/{signatureId}/verify` require `core.audit.verify`, enforce `ClinicalTenantId` isolation, cap page size at 200, reject inverted date ranges (`from > to`), exclude blinded randomization entity types (`allocate`, `TreatmentArm`, `RandomizationScheme`) unless the caller holds unblinding authority, and verify each receipt's keyed HMAC-SHA256 digest before returning `signature_hash_valid`.
3. **Attributed Audit Export Contract:** CSV and JSON exports from the Assure Auditor workspace must include all 23 ALCOA+ and Part 11 receipt fields (entry ID, sequence, UTC & local IANA timestamps, actor identity/name/role, action, entity type/ID, reason for change, before/after JSON values, chain hash & predecessor hash, and correlated signature receipt ID, signer display name/role, meaning, signed timestamp, signature hash, and hash verification status).
4. **Signing Convergence:** `AuditorExportModal.vue`, `AssureLiveQualityWorkbench.vue`, and `AuditView.vue` must use `SignatureCaptureModal` (`ClinicalSignatureModal`) with explicit `Part11AttestationContext`. Raw `X-Sig-Token` manual inputs, hardcoded signer names, and quarantined `/api/v1/etmf/documents/{id}/sign-off` calls are prohibited in live flows.

## 5. Consequences & Trade-offs

- **Positive Impact:** Regulators and auditors can inspect live hash-chained Kernel evidence, verify all 10 PostgreSQL audit schemas with immediate tamper localization, verify Part 11 signature receipts, and export complete ALCOA+ CSV/JSON packages directly from `/assure/auditor`.
- **Negative Impact / Technical Debt:** Client-side correlation matches receipts within the fetched page window; very large audit exports spanning > 200 receipts should use server-assembled PDF/A-2b Inspection Binders (`POST /api/v1/assure/inspection-binder`).
- **Mitigation Strategy:** Keep bounded pagination (`limit <= 200`) on interactive queries and provide one-click Part 11-signed Inspection Binder assembly for full-study archival exports.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `platform/core/Cadence.Core.GxP/Signatures/GxPSignatureReceiptStore.cs`
  - `platform/host/Cadence.Platform.Host/CoreSignatureReceiptEndpoints.cs`
  - `platform/host/Cadence.Platform.Host/CoreEndpoints.cs`
  - `apps/web/src/api/auditor.ts`, `apps/web/src/composables/useAuditorQueries.ts`, `apps/web/src/stores/auditor.ts`
  - `apps/web/src/views/AuditorView.vue`, `apps/web/src/views/AuditView.vue`
  - `apps/web/src/components/auditor/AuditChainVerificationBanner.vue`, `AuditTrailViewer.vue`, `AuditorExportModal.vue`
  - `apps/web/src/components/quality/AssureLiveQualityWorkbench.vue`
- **Verification Plan:**
  - Unit tests: `tests/Cadence.UnitTests/Audit/GxPSignatureReceiptStoreListTests.cs`
  - HTTP integration tests: `tests/Cadence.IntegrationTests/Core/CoreSignatureReceiptEndpointsIntegrationTests.cs`
  - PostgreSQL 18 integration tests: `tests/Cadence.IntegrationTests/Database/CoreSignatureReceiptPostgresTests.cs`
  - Frontend tests: `apps/web/tests/views/AuditorView.spec.ts`, `apps/web/tests/components/AuditView.spec.ts`, `apps/web/tests/auditor_portal.test.js`, `apps/web/tests/assure_quality_cockpit_live.spec.ts`
