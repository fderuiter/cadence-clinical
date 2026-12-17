# ADR-PLATFORM-20261209-consent-disclosure-audit-and-subscription-activation-governance: Consent Disclosure Decision Auditing and Subscription Activation Governance

- **ID:** ADR-PLATFORM-20261209-consent-disclosure-audit-and-subscription-activation-governance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching, ADR-2664
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.UnitTests/Bc06ConsentDisclosureAuditTests.cs, tests/Cadence.UnitTests/Kernel/Bc06ClinicalNotificationSubscriptionTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-785`, `CORE-FEAT-783`, and `CORE-AMB-731` require explicit governance rules for:

1. Auditing consent-governed disclosure decisions—covering **both** permitted and policy-denied disclosures—with permitted policy context and immutable Merkle-chain integrity.
2. Enforcing zero-leak masked retrieval so unrelated or unauthorized callers cannot observe protected disclosure decisions, counts, participant identifiers, or policy details.
3. Aligning subscription activation governance with strict tenant/study/site isolation and keeping `Cadence.Beacon.Portal` 100% database-free.

## 2. Decision Drivers & Constraints

- **Both Outcomes Audited:** Policy-denied disclosure attempts are as compliance-critical as permitted disclosures under 21 CFR Part 11 and clinical privacy regulations.
- **Zero-Leak Masked Retrieval:** Unauthorized or out-of-scope callers must receive an empty list without exposing total decision counts, participant IDs, consent directive IDs, or denial codes.
- **Physical Perimeter Preservation:** Disclosure evaluation and audit endpoints belong exclusively to the authenticated Beacon staff surface (`/api/v1/beacon/...`) and `Cadence.Core.GxP`, never inside the DB-free `Cadence.Beacon.Portal`.

## 3. Options Considered

### Option 1: Audit only permitted disclosures and return 403/counts on unauthorized audit queries

- **Pros:** Simpler logging path.
- **Cons:** Violates `CORE-FEAT-785` (misses policy-denied decisions) and leaks existence/count metadata to unauthorized callers.

### Option 2: Merkle-chained `IConsentDisclosureAuditService` in `Cadence.Core.GxP` + zero-leak masked retrieval in Beacon staff API (Selected)

- **Pros:** Records both `Permitted` and `Denied` decisions with normalized policy context (`PolicyId`, `PolicyVersion`, `PurposeOfUse`, `ConsentDirectiveId`, `DataCategories`, `DenialCode`) in `IGxPMerkleAuditService` using `IGxPClock`; masks out-of-scope queries to empty results with zero metadata leakage; keeps `Cadence.Beacon.Portal` untouched and DB-free.
- **Cons:** Governance audit roles (`ComplianceAuditor`, `QualityAssurance`, `PrivacyOfficer`, `TenantAdmin`) must be explicitly granted to read cross-study disclosure logs within a tenant.

## 4. Decision Outcome

1. **Consent Disclosure Decision Auditing (`CORE-FEAT-785`, `CORE-AMB-731`):**
   - `IConsentDisclosureAuditService` (`platform/core/Cadence.Core.GxP/Audit/ConsentDisclosureAudit.cs`) records every consent-governed disclosure evaluation—both `ConsentDisclosureOutcome.Permitted` and `ConsentDisclosureOutcome.Denied`—into `IGxPMerkleAuditService` under entity `"ConsentDisclosureDecision"` with `IGxPClock.UtcNow`.
   - Each record captures permitted policy context (`PolicyId`, `PolicyVersion`, `PurposeOfUse`, `ConsentDirectiveId`, `DataCategories`, `DenialCode`) without embedding restricted clinical payloads, and rejects `"system"` or empty actor IDs.
2. **Zero-Leak Masked Retrieval:**
   - `QueryDecisions` enforces strict tenant isolation plus caller scope (`HasGovernanceAuditPrivilege` or explicit `AuthorizedStudyKeys` / `AuthorizedSiteKeys` / `AuthorizedParticipantKeys`).
   - Out-of-scope or unauthorized callers receive `Items = []` (`Masked = true`) with zero counts, IDs, or policy details disclosed.
   - `BeaconDisclosureAuditEndpoints` exposes staff-only `POST /api/v1/beacon/studies/{studyKey:guid}/consent-disclosures/evaluate` and `GET /api/v1/beacon/studies/{studyKey:guid}/consent-disclosures/audit`, keeping `Cadence.Beacon.Portal` 100% DB-free.
3. **Subscription Activation Governance (`CORE-FEAT-783`, `CORE-AMB-731`):**
   - Subscription activation requires explicit profile validation against `INotificationChannelProfileProvider` as defined in `ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching`; disabled channels remain `Inactive` with zero deliveries.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `CORE-FEAT-785`, `CORE-FEAT-783`, and `CORE-AMB-731` under `PRD-SYS-001` with Merkle-verified disclosure trails, zero-leak retrieval, and preserved Beacon Portal isolation.
- **Trade-off:** Staff callers without a governance audit role can inspect disclosure audit records only within their explicitly assigned study and site scopes.

## 6. Implementation & Verification

- **Implementation:** `platform/core/Cadence.Core.GxP/Audit/ConsentDisclosureAudit.cs`, `platform/core/Cadence.Core.GxP/Modules/GxPModules.cs`, and `products/beacon/Cadence.Products.Beacon/Endpoints/BeaconDisclosureAuditEndpoints.cs`.
- **Verification:** `products/beacon/tests/Cadence.Products.Beacon.UnitTests/Bc06ConsentDisclosureAuditTests.cs` verifies Merkle-chained recording of permitted and policy-denied disclosures and zero-leak masked retrieval for unrelated/unauthorized callers.
