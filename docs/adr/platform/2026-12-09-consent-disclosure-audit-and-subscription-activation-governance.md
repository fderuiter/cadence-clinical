# ADR-PLATFORM-20261209-consent-disclosure-audit-and-subscription-activation-governance: Consent Disclosure Decision Auditing and Subscription Activation Governance

- **ID:** ADR-PLATFORM-20261209-consent-disclosure-audit-and-subscription-activation-governance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-17
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching, ADR-2664
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.UnitTests/Bc06ConsentDisclosureAuditTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconDisclosureAuditEndpointsTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconDisclosureAuditPostgresTests.cs, tests/Cadence.UnitTests/Kernel/Bc06ClinicalNotificationSubscriptionTests.cs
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

### Option 2: Durable PostgreSQL `beacon.consent_disclosure_audit_records` + Server-Evaluated `IConsentDisclosureAuditService` + Fail-Closed Masked Retrieval (Selected)

- **Pros:** Persists both `Permitted` and `Denied` decisions durably in PostgreSQL (`beacon.consent_disclosure_audit_records` with forced tenant RLS) and chains Merkle audit entries into `beacon.audit_log_entries` via `IGxPMerkleAuditService<BeaconDbContext>` using `IGxPClock`; computes outcomes and canonical denial codes server-side from live durable Beacon consent/eligibility state under `beacon.consent.write`; enforces fail-closed site scoping (`SiteScopeUnrestricted = false` default and `caller.AssignedSites`); masks out-of-scope queries to empty results with zero metadata leakage; keeps `Cadence.Beacon.Portal` untouched and DB-free.
- **Cons:** Canonical governance audit roles (`auditor`, `inspector`, `regulatory_inspector`, `sysadmin` via `RoleNormalization.GetNormalizedRoles`) must be explicitly granted to read cross-study/cross-site disclosure logs within a tenant.

## 4. Decision Outcome

1. **Consent Disclosure Decision Auditing (`CORE-FEAT-785`, `CORE-AMB-731`):**
   - `PostgresBeaconConsentDisclosureAuditService` (`products/beacon/Cadence.Products.Beacon/Audit/PostgresBeaconConsentDisclosureAuditService.cs`) persists every consent-governed disclosure evaluation—both `ConsentDisclosureOutcome.Permitted` and `ConsentDisclosureOutcome.Denied`—atomically into `beacon.consent_disclosure_audit_records` (forced PostgreSQL tenant RLS) and `beacon.audit_log_entries` under entity `"ConsentDisclosureDecision"` with `IGxPClock.UtcNow`. The in-memory `ConsentDisclosureAuditService` in `Cadence.Core.GxP` is retained strictly for non-PostgreSQL unit tests.
   - `BeaconConsentDisclosureEvaluator` evaluates live durable participant eligibility, withdrawal, re-consent, and active consent records server-side; callers cannot forge `Outcome`, `DenialCode`, or `ConsentDirectiveId`.
   - Each record captures permitted policy context (`PolicyId`, `PolicyVersion`, `PurposeOfUse`, `ConsentDirectiveId`, `DataCategories`, `DenialCode`) without embedding restricted clinical payloads, and rejects `"system"` or empty actor IDs.
2. **Write Capability Separation & Zero-Leak Fail-Closed Masked Retrieval:**
   - `POST /api/v1/beacon/studies/{studyKey:guid}/consent-disclosures/evaluate` requires `beacon.consent.write` and enforces participant site scope even when `siteKey` is omitted in the request body (rejecting conflicting or unknown sites for site-scoped callers with `403`).
   - `GET /api/v1/beacon/studies/{studyKey:guid}/consent-disclosures/audit` requires `beacon.consent.read` and enforces strict tenant isolation (backed by PostgreSQL RLS) plus fail-closed site scoping (`ConsentDisclosureAuditQuery.SiteScopeUnrestricted = false` default, binding site-scoped callers to `caller.AssignedSites` even when `?siteKey=` is omitted).
   - Canonical governance audit roles (`auditor`, `inspector`, `regulatory_inspector`, `sysadmin`, resolved via `Cadence.Security.Rbac.RoleNormalization.GetNormalizedRoles`) grant study-wide disclosure audit visibility strictly within the caller's tenant.
   - Out-of-scope or unauthorized callers receive `Items = []` (`Masked = true`) with zero counts, IDs, or policy details disclosed, keeping `Cadence.Beacon.Portal` 100% DB-free.
3. **Subscription Activation Governance (`CORE-FEAT-783`, `CORE-AMB-731`):**
   - Subscription activation requires explicit profile validation against `INotificationChannelProfileProvider` as defined in `ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching`; disabled channels remain `Inactive` with zero deliveries.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `CORE-FEAT-785`, `CORE-FEAT-783`, and `CORE-AMB-731` under `PRD-SYS-001` with durable RLS-protected PostgreSQL storage, server-evaluated consent outcomes, Merkle-verified disclosure trails, fail-closed zero-leak retrieval, and preserved Beacon Portal isolation.
- **Trade-off:** Staff callers without a canonical governance audit role (`auditor`, `inspector`, `regulatory_inspector`, `sysadmin`) can inspect disclosure audit records only within their explicitly assigned study and site scopes.

## 6. Implementation & Verification

- **Implementation:** `platform/core/Cadence.Core.GxP/Audit/ConsentDisclosureAudit.cs`, `products/beacon/Cadence.Products.Beacon/Persistence/BeaconConsentDisclosureAuditRecord.cs`, `products/beacon/Cadence.Products.Beacon/Persistence/BeaconDbContext.cs`, `products/beacon/Cadence.Products.Beacon/Audit/PostgresBeaconConsentDisclosureAuditService.cs`, `products/beacon/Cadence.Products.Beacon/Audit/BeaconConsentDisclosureEvaluator.cs`, `products/beacon/Cadence.Products.Beacon/Endpoints/BeaconDisclosureAuditEndpoints.cs`, and `products/beacon/Cadence.Products.Beacon/BeaconModule.cs`.
- **Verification:** `products/beacon/tests/Cadence.Products.Beacon.UnitTests/Bc06ConsentDisclosureAuditTests.cs`, `products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconDisclosureAuditEndpointsTests.cs`, and `products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconDisclosureAuditPostgresTests.cs` verify PostgreSQL durability and forced tenant RLS, write capability separation, server-evaluated consent outcomes, fail-closed site scoping, canonical governance role normalization, and zero-leak masked retrieval.
