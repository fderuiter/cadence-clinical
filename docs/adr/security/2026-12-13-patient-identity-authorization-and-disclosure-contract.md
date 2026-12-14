# ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract: Patient Identity Authorization, Visibility-Filtered Search, and Audited Disclosure Contract

- **ID:** ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract
- **Date:** 2026-12-13
- **Last-Revised:** 2026-12-13
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity, Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2449, ADR-2455, ADR-2457, ADR-2458, ADR-2471, ADR-2548
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/IdentifierValueValidatorTests.cs, tests/Cadence.UnitTests/Kernel/PatientIdentityCommandTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelPatientIdentityPostgresTests.cs, apps/web/tests/patient_identity_stewardship.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, 21 CFR Part 11, GDPR/HIPAA identity minimization, and `WORK-FEAT-739` through `WORK-FEAT-745` (`bc-07-patient-identity-and-stewardship.md`), Cadence Clinical's vault-backed patient identity stewardship surface introduces configurable identifier policies, general patient registration, preferred identifier management, identifier withdrawal, duplicate patient consolidation, and unified candidate search.

`WORK-AMB-716` identified an open authorization-contract ambiguity across read, list, count, and mutation operations:

1. **Missing Operation Authority:** When a caller lacks an operation grant (e.g., `patient.search`, `patient.register`, `patient.identifier.manage`, `patient.identifier.withdraw`, `patient.consolidate`), must the endpoint fail closed with an explicit denial and zero data/count leakage?
2. **Granted Operation with Target-Scope Restrictions:** When a caller holds `patient.search` at tenant level but their `INodeVisibility` grants only cover a subset of sites or participants, must the endpoint return a visibility-filtered result set whose `totalDistinctPatients` count and pagination reflect only visible records (never leaking existence of out-of-scope patients)?
3. **PII Disclosure Boundary:** When a caller holds `patient.search` without `identity.person.reveal`, what fields may be returned?

## 2. Decision Drivers & Constraints

- **Fail-Closed Operation Authorization:** Missing operation grants MUST return `403 Forbidden` (`K.Authorization.Denied`) with zero patient records, zero candidate counts, and zero identifier metadata.
- **No Existence Oracle on Counts or Pagination:** For granted collection/search operations (`patient.search`), `INodeVisibility` filtering MUST execute **before** deduplication totals (`totalDistinctPatients`) and pagination (`limit`) are computed, so invisible patients never inflate counts or shift pages.
- **Vault Isolation & Zero Cross-Schema Joins:** Direct patient demographics and raw identifier values reside strictly in `identity_vault.*` (envelope-encrypted with per-tenant HKDF keys and `FORCE ROW LEVEL SECURITY`, accessed only via `SECURITY DEFINER` functions). `kernel.identifier_types` and `kernel.patient_moved_links` remain strictly non-PII/pseudonymous with zero cross-schema SQL joins.
- **Audited Reveal Separation:** `patient.search` authorizes candidate lookup via HMAC-SHA256 blind indexes without unsealing direct identifiers. Unsealing display names and raw identifier values requires an additional `identity.person.reveal` capability check and emits a structured disclosure audit event.
- **Explicit Denial on Targeted Mutations:** Targeted mutations (`SetPreferredPatientIdentifier`, `WithdrawPatientIdentifier`, `ConsolidateDuplicatePatients`, `RegisterPatient`, `ConfigureIdentifierType`) always execute through `IKernelCommandSender` and fail closed with `403 Forbidden` when the caller lacks authority on the target resource (or both old and proposed scopes for type/scope transitions).

## 3. Options Considered

### Option 1: Return `403 Forbidden` Whenever Any Matched Candidate Is Out of Scope

- **Overview:** Reject the entire `GET /api/v1/kernel/patients/search` request with `403 Forbidden` if any blind-index match falls outside the caller's `INodeVisibility` scope.
- **Pros:**
  - ✅ Simple to implement as a single boolean check.
- **Cons:**
  - ❌ Creates a cross-site existence oracle: a caller at Site A searching for a common surname receives `403` when a patient with that surname exists at Site B, leaking Site B's population.
  - ❌ Breaks multi-site clinical workflows where coordinators search within their own authorized sites.

### Option 2: Fail-Closed Operation Gate + Pre-Count `INodeVisibility` Filtering + Separated `identity.person.reveal` Disclosure (Selected)

- **Overview:** Enforce a strict three-tier boundary:
  1. **Operation Gate (Fail-Closed):** Every endpoint verifies its operation capability first (`patient.search` on search; `IKernelCommandSender` authority evaluation on all mutations). Missing operation authority returns `403 Forbidden` with zero data and zero count.
  2. **Collection Visibility Filtering (Pre-Count):** On `GET /api/v1/kernel/patients/search`, vault blind-index search filters out voided, erased, and superseded patients and deduplicates by `participant_id`; the API then applies `INodeVisibility` (`KernelReadMasking`) to every candidate **before** computing `totalDistinctPatients` and slicing to `limit`.
  3. **Audited PII Disclosure Separation:** `GET /api/v1/kernel/patients/search` returns strictly pseudonymous `participantId`, `participantRef`, and preferred identifier metadata (`displayName: null`, `preferredIdentifier.value: null`, `identityRevealed: false`). Unsealing a patient's display name and active identifier values requires an explicit single-participant `POST /api/v1/kernel/patients/{participantId}/reveal` request executing `RevealPatientIdentity` (`identity.person.reveal`) through `IKernelCommandSender` with a mandatory `Idempotency-Key` and `ReasonForChange`, committing a tamper-evident `kernel.audit_entries` record and `PatientIdentityRevealed` event in the same transaction before vault decryption.
- **Pros:**
  - ✅ Eliminates existence oracles on both denied operations (`403`, zero count) and scoped searches (`totalDistinctPatients` reflects only visible active patients).
  - ✅ Preserves least-privilege separation between operational candidate lookup (`patient.search`) and PII unsealing (`identity.person.reveal`).
  - ✅ Keeps all mutations auditable, idempotent, and fail-closed through `IKernelCommandSender`.
- **Cons:**
  - ❌ Visibility filtering in the API layer requires fetching a bounded pre-filter candidate cap (`1000`) from the vault function before slicing to `limit`.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 resolves `WORK-AMB-716` unambiguously across read, search/count, and mutation boundaries while upholding Cadence's IdentityVault isolation (`ADR-2458`), grant-based visibility (`ADR-2457`), masking (`ADR-2471`), and command-pipeline authority (`ADR-2449`, `ADR-2455`) invariants.

## 5. Consequences & Trade-offs

- **Positive Impact:** Callers without `patient.search` receive an immediate `403 Forbidden` with zero leaked counts or records; callers with scoped visibility see accurate, deduplicated `totalDistinctPatients` counts without existence leaks; PII reveal stays strictly separated under `identity.person.reveal`; all five stewardship mutations fail closed via `IKernelCommandSender`.
- **Negative Impact / Technical Debt:** High-cardinality surname prefixes shared by more than `1000` active patients within a single tenant could truncate before visibility filtering until cursor-based vault pagination is introduced.
- **Mitigation Strategy:** Enforce minimum search length (`MinSearchLength >= 2`, configurable per identifier type), require `IDENTITY_VAULT_MASTER_KEY_BASE64` outside `Development`/`Testing`, and verify all authorization, visibility-count, and reveal boundaries in live PostgreSQL 18 integration tests.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Identity/IdentifierValueValidator.cs`, `PatientIdentityContracts.cs`
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Commands/PatientIdentityCommands.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Identity/IdentitySealer.cs`, `IdentityVaultPorts.cs`, `PatientIdentityCommandHandlers.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/IdentityVault/PatientIdentityVaultSql.cs`, `KernelPatientIdentityStewardshipStore.cs`
  - `packages/kernel/src/Cadence.Kernel.Api/KernelPatientIdentityEndpoints.cs`, `KernelPatientIdentityResponses.cs`
  - `apps/web/src/api/patientIdentityApi.ts`, `composables/usePatientCandidateSearch.ts`, `components/canvas/RegisterPatientDrawer.vue`, `components/canvas/CanvasPalette.vue`
- **Verification Plan:**
  - Unit tests: `tests/Cadence.UnitTests/Kernel/IdentifierValueValidatorTests.cs`, `tests/Cadence.UnitTests/Kernel/PatientIdentityCommandTests.cs`.
  - Live PostgreSQL 18 integration tests: `tests/Cadence.IntegrationTests/Kernel/KernelPatientIdentityPostgresTests.cs`.
  - Frontend tests: `apps/web/tests/patient_identity_stewardship.spec.ts`.
  - Governance checks: `node scripts/generate-adr-register.mjs --check`, `node scripts/generate-parity-views.mjs --dry-run`, `Cadence.ArchitectureTests`.
