# ADR-SECURITY-20261209-deferred-sig-token-enlistment-and-keyed-hmac-receipts: Ambient Deferred Signature Token Enlistment, Keyed HMAC-SHA256 Receipts, and Regulated Route Enforcement

- **ID:** ADR-SECURITY-20261209-deferred-sig-token-enlistment-and-keyed-hmac-receipts
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2449, ADR-2515, ADR-2668
- **Enforced-By:** tests/Cadence.UnitTests/Security/ProductSigningEndpointGovernanceTests.cs, products/beacon/tests/Cadence.Products.Beacon.UnitTests/BeaconSubjectConsentSignatureEndpointTests.cs, products/atlas/tests/Cadence.Products.Atlas.UnitTests/AtlasDelegationHttpEndpointTests.cs, tests/Cadence.UnitTests/Core/GxPESignatureHmacTests.cs, tests/Cadence.IntegrationTests/Database/AtomicSignatureConsumptionPostgresTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelSignatureEnlistmentPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, Under 21 CFR Part 11 (§11.100, §11.200), `SRS-SYS-005`, and Cadence Clinical's regulated audit and electronic signature contract (`PLAT-FEAT-703`), every step-up re-authenticated mutation (`X-Sig-Token`) and electronic signature receipt must guarantee three invariants:

1. **Atomic Single-Use Token Consumption:** Consuming an `X-Sig-Token` `jti` inside an endpoint filter _before_ the business transaction commits creates a split-brain window: a rolled-back clinical write burns the user's token (forcing re-authentication on retry), while an un-enlisted write can diverge from token consumption under concurrent replay.
2. **Non-Forgeable, Durable Electronic Signature Receipts:** Unkeyed SHA-256 hashes over public metadata fields can be forged by anyone who can read the record, and in-memory-only receipt storage loses verification state across process restarts.
3. **Complete Regulated Route Coverage and Server-Verified Signer Claims:** Regulated signing routes across products (including Atlas Delegation of Authority grant/revoke and Beacon subject informed consent capture) must carry explicit `ElectronicSignatureRequired` endpoint metadata and derive signer identity/token attribution exclusively from verified `X-Sig-Token` claims rather than caller-supplied body fields.

## 2. Decision Drivers & Constraints

- **21 CFR Part 11 Atomicity & Non-Repudiation:** Business write, `core.consumed_signature_tokens` insertion, and durable HMAC-SHA256 receipt persistence must commit or roll back atomically inside the same PostgreSQL transaction.
- **2+8 Architectural Boundary & Clean Dependencies:** `Cadence.Kernel.Abstractions` must remain free of EF Core and Npgsql dependencies; transactional enlistment must cross the HTTP filter → product/kernel transaction boundary via a narrow ambient contract (`ISigTokenTransactionParticipant` / `SigTokenTransactionAmbient`).
- **Fail-Closed Secret Hygiene & Key Rotation:** HMAC signing keys must be externally configured, at least 32 characters, validated at startup (`GxPSignatureKeyStartupCheck`), and support zero-downtime key rotation via `KeyId` (`GXP_ESIGN_HMAC_KEY_ID` + `GXP_ESIGN_HMAC_KEY_ROTATED_*`).
- **Automated Regression Governance:** New product services injecting `IGxPESignatureService` must be prevented from shipping ungated HTTP signing endpoints.

## 3. Options Considered

### Option 1: Eager Token Consumption in Endpoint Filter with Application-Level Compensation

- **Overview:** Consume `X-Sig-Token` immediately in `ElectronicSignatureEndpointFilter`, and delete the row from `core.consumed_signature_tokens` in a `catch` block if the handler throws.
- **Pros:**
  - ✅ No ambient enlistment plumbing required in `GxPProductWriteTransaction` or `KernelCommandTransaction`.
- **Cons:**
  - ❌ Process crash or connection drop between consumption and compensation permanently burns valid tokens or leaves inconsistent state.
  - ❌ Two separate database transactions cannot provide true ACID isolation against concurrent replay races.

### Option 2: Ambient Deferred Signature Token Enlistment with Keyed HMAC-SHA256 Receipts and Governance Enforcement (Selected)

- **Overview:** `ElectronicSignatureEndpointFilter` verifies `X-Sig-Token` signature, expiry, subject, action path, and semantic action, then pushes an `ISigTokenTransactionParticipant` into `SigTokenTransactionAmbient`. Both `GxPProductWriteTransaction` (product schemas) and `KernelCommandTransaction` (kernel schema) enlist and execute `INSERT INTO core.consumed_signature_tokens ... ON CONFLICT DO NOTHING` on the _same_ open `DbConnection`/`DbTransaction` prior to commit (with a fallback post-handler consumption path only for non-transactional endpoints). `GxPESignatureService` computes keyed HMAC-SHA256 receipts (`KeyId` + 64-char hex digest) persisted durably via `PostgresGxPSignatureReceiptStore`. Atlas DoA and Beacon consent routes enforce `.RequireGxPProductSignature(...)` and resolve verified signer claims server-side, backed by an automated endpoint governance test.
- **Pros:**
  - ✅ True PostgreSQL ACID atomicity across business state, token consumption, and durable signature receipt; rolled-back writes preserve the unused token and concurrent replays yield exactly one winner with zero partial writes.
  - ✅ Zero-dependency ambient interface keeps `Cadence.Kernel.Abstractions` clean.
  - ✅ Unkeyed SHA-256 forgery is cryptographically rejected; key rotation preserves historical receipt verification.
  - ✅ Endpoint metadata governance test catches ungated product signing routes in CI.
- **Cons:**
  - ❌ Requires every transactional write path (`GxPProductWriteTransaction` and `KernelCommandTransaction`) to honor `SigTokenTransactionAmbient.Current`.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Only Option 2 achieves true PostgreSQL transactional atomicity between business mutations and single-use `X-Sig-Token` consumption without violating the 2+8 architecture boundaries, while simultaneously closing the HMAC forgery, durability, and Atlas/Beacon route enforcement gaps in `PLAT-FEAT-703`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Rolled-back clinical writes never burn a clinician's `X-Sig-Token`; concurrent replay attacks are serialized by PostgreSQL's unique primary key on `core.consumed_signature_tokens` inside the business transaction; forged unkeyed SHA-256 receipts are rejected; all Atlas DoA and Beacon consent routes enforce step-up re-authentication and server-verified signer attribution.
- **Negative Impact / Technical Debt:** Services that use `IGxPESignatureService` exclusively for read-only verification (such as `AssureInspectionBinderVerifier`) must be explicitly documented in the governance test's read-only verifier allowlist.
- **Mitigation Strategy:** Real PostgreSQL 18 integration tests (`AtomicSignatureConsumptionPostgresTests`, `KernelSignatureEnlistmentPostgresTests`) and `ProductSigningEndpointGovernanceTests` execute in CI to prevent regressions.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Security/SigTokenTransactionAmbient.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Commands/KernelCommandTransaction.cs`
  - `packages/security/src/Authentication/ElectronicSignatureEndpointFilter.cs`, `SigTokenVerifier.cs`
  - `packages/database/src/GxPProductWriteTransaction.cs`, `Signatures/PostgresSigTokenUseStore.cs`
  - `platform/core/Cadence.Core.GxP/Signatures/GxPESignature.cs`, `GxPSignatureKeyProvider.cs`, `GxPSignatureReceiptStore.cs`
  - `products/atlas/Cadence.Products.Atlas/Endpoints/AtlasEndpoints.cs`, `Delegation/AtlasDelegationService.cs`
  - `products/beacon/Cadence.Products.Beacon/Endpoints/BeaconSubjectEndpoints.cs`, `Subjects/BeaconSubjectService.cs`
- **Verification Plan:**
  - Unit & HTTP endpoint tests: `GxPESignatureHmacTests`, `ProductSigningEndpointGovernanceTests`, `AtlasDelegationHttpEndpointTests`, `BeaconSubjectConsentSignatureEndpointTests`.
  - Real PostgreSQL 18 integration tests: `AtomicSignatureConsumptionPostgresTests`, `SignatureTokenSingleUsePostgresTests`, `KernelSignatureEnlistmentPostgresTests`.
  - Governance & architecture gates: `AdrGovernanceTests`, `ParityLedgerGovernanceTests`, `LegacyRatchetTests`, `DirectStateWriteSentinelTests`.
