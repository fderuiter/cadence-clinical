# ADR-KERNEL-20261209-bounded-audit-evidence-retrieval-and-retention: Bounded Audit Evidence Retrieval, Envelope v2, and Retention Invariance

- **ID:** ADR-KERNEL-20261209-bounded-audit-evidence-retrieval-and-retention
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2449, ADR-2485, ADR-2664
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Bc06EvidenceAndSignatureTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-742`, `CORE-FEAT-743`, `PLAT-NFR-702`, and `CORE-AMB-708` require:

1. Attributable clinical audit evidence capturing delegated OAuth/SMART client identity (`DelegatedClientId`), clinical event time (`OccurredValid`), aggregate version (`AggregateVersion`), and command outcome (`Committed`, `Denied`, `Refused`) inside the cryptographic hash chain without breaking verification of pre-existing `v1` audit rows.
2. Bounded read-only time-window retrieval (`[From, To]`) over both the activity stream and audit evidence without mutating or truncating retained records, while enforcing live `INodeVisibility` masking so restricted or blinded records are never leaked.

## 2. Decision Drivers & Constraints

- **Backward-Compatible Cryptographic Verification:** Existing `audit_entries` rows hashed under `cadence.kernel.audit/v1` must continue to verify bit-for-bit without migration-time rehashing.
- **One-Byte Tamper Detection:** Any 1-byte modification across entry, amendment, signature, export, or restore stages—including `DelegatedClientId`, `OccurredValid`, or `Outcome`—must break chain verification (`PLAT-NFR-702`).
- **Retention Invariance & Zero-Leak Reads:** Bounded `[From, To]` queries must execute strictly read-only (`AsNoTracking`) and exclude entries whose target nodes are masked by `INodeVisibility`.
- **Deterministic Time:** All timestamps derive exclusively from `IClock`.

## 3. Options Considered

### Option 1: Mutate `v1` hash formula in place and filter audit records in memory without upper bounds

- **Pros:** Fewer columns in `audit_entries`.
- **Cons:** Breaks cryptographic verification of all pre-existing `v1` rows and allows unbounded memory scans.

### Option 2: Versioned `HashVersion` (`v1` / `v2`) + indexed `[From, To]` read-only `IAuditEvidenceReader` (Selected)

- **Pros:** Preserves 100% backward compatibility with `v1` rows while cryptographically binding `DelegatedClientId`, `OccurredValid`, and `Outcome` on all new `v2` rows; supports indexed bounded retrieval with live `INodeVisibility` enforcement and zero retention mutation.
- **Cons:** Adds four columns and one composite index `(tenant_id, recorded_at, sequence)` to `kernel.audit_entries`.

## 4. Decision Outcome

1. **Audit Hash Envelope v2 (`CORE-FEAT-742`, `PLAT-NFR-702`):**
   - `AuditEntryRecord` carries `DelegatedClientId`, `OccurredValid`, `Outcome` (default `"Committed"`), and `HashVersion` (default `"cadence.kernel.audit/v1"` for pre-existing rows).
   - `KernelCommandTransaction` writes all new entries with `HashVersion = "cadence.kernel.audit/v2"` and populates `DelegatedClientId`, `OccurredValid`, `AggregateVersion`, and `Outcome`.
   - `KernelAuditHash.Compute(AuditEntryRecord)` dispatches to `ComputeV1` for `v1` rows and `ComputeV2` for `v2` rows, using distinct domain-separation prefixes so any 1-byte modification invalidates the hash chain.
2. **Bounded Retrieval & Retention Invariance (`CORE-FEAT-743`, `CORE-AMB-708`):**
   - `ActivityQuery` accepts an optional `To` upper bound (`from <= to`), validated at `GET /api/v1/kernel/activity`.
   - `IAuditEvidenceReader` / `KernelAuditEvidenceReader` exposes `GET /api/v1/kernel/evidence/audit` with `[from, to]` bounds, read-only `AsNoTracking()` queries over `(TenantId, RecordedAt, Sequence)`, and live `INodeVisibility` filtering (zero-leak exclusion of restricted/blinded entries).
   - Bounded retrieval never mutates, archives, or truncates retained audit records; retention lifecycle remains governed by immutable database triggers and per-tenant archive policy.

## 5. Consequences & Trade-offs

- **Positive Impact:** Satisfies 21 CFR Part 11, EU Annex 11, and ALCOA+ attribution, tamper-evidence, and bounded audit inspection requirements (`PRD-SYS-001`) without invalidating historical chains.
- **Trade-off:** Audit verifiers must honor `HashVersion` per row when replaying mixed `v1`/`v2` chains.

## 6. Implementation & Verification

- **Implementation:** `CommandRecords.cs`, `KernelAuditHash.cs`, `KernelCommandTransaction.cs`, `ActivityStream.cs`, `ActivityProjection.cs`, `KernelActivityEndpoints.cs`, `IAuditEvidenceReader.cs`, `KernelAuditEvidenceReader.cs`, `KernelEvidenceAuditEndpoints.cs`, and EF Core migration `20261209215722_AddBc06EvidenceSignaturesAndNotifications`.
- **Verification:** `tests/Cadence.UnitTests/Kernel/Bc06EvidenceAndSignatureTests.cs` verifies v2 hash chaining, v1 backward compatibility, 1-byte tamper detection across entry/amendment/signature/export/restore, and bounded `[From, To]` retrieval without mutating retained records.
