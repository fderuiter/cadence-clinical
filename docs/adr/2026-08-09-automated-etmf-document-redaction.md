# ADR-2349: Automated eTMF Document Redaction

- **ID:** ADR-2349
- **Date:** 2026-08-09
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-08-09-automated-etmf-document-redaction.md
- **Scope:** Atlas
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

Also known as: ADR-065 (former number)

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

To meet strict regulatory compliance standards (such as FDA 21 CFR Part 11 and GDPR/HIPAA), clinical documents stored in the electronic Investigator Site File (eISF) and electronic Trial Master File (eTMF) containing unblinded patient data or personally identifiable information (PII) must be de-identified before external distribution or inspection. Manually redacting these documents is error-prone, labor-intensive, and difficult to audit. We need an automated, auditable, and secure eTMF redaction pipeline that detects and masks PII/PHI categories while producing verifiable cryptographic manifests.

This decision implements requirements under Trace-12.

## 2. Decision Drivers & Constraints

- **GxP & 21 CFR Part 11 Compliance:** Every redaction operation must be fully auditable, require reason justifications, and preserve unredacted originals for authorized personnel.
- **Privacy:** The redacted output and any returned metadata or logs must never contain raw matched identifiers.
- **Role-Based Access Control (RBAC):** Inspectors and auditors are restricted to read-only access and must never see raw unredacted data if a redacted successor exists, nor perform redactions.

## 3. Options Considered

### Option 1: Client-Side Redaction Only

- **Overview:** Rely on the frontend or external clients to redact text and send the redacted text directly to the eTMF backend.
- _**Pros:**_
  - ✅ Offloads compute overhead from the backend.
- _**Cons:**_
  - ❌ No central verification or standard automated detection rules.
  - ❌ Susceptible to data leakage if client rules differ.

### Option 2: Server-Side Automated Redaction Endpoint (Selected)

- **Overview:** Implement a dedicated, authenticated `/auto-redact` endpoint under the eTMF API that loads the requested source version, executes the shared `DeidDetector` package, applies configured transforms, persists the redacted successor as a new version, and logs a tamper-evident signed manifest.
- _**Pros:**_
  - ✅ Guarantees consistent compliance logic across all clients.
  - ✅ Symmetrically signs the manifest, verifying integrity.
  - ✅ Supports easy policy changes (HIPAA vs. EU_CTR).
- _**Cons:**_
  - ❌ Higher server-side CPU utilization for pattern matching on large documents.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Implementing automated server-side redaction ensures central control over clinical PII/PHI policies. It enforces robust security boundaries, preventing silent data leakage while maintaining full 21 CFR Part 11 GxP compliance through non-sensitive database-level REDACT audit events.

## 5. Consequences & Trade-offs

- **Positive Impact:** Automated detection dramatically reduces human error and ensures proper separation of role privileges (Auditors/Inspectors see redacted content; Sponsors/CRAs see unredacted).
- **Negative Impact / Technical Debt:** Added CPU overhead during pattern scanning on large text fields.
- **Mitigation Strategy:** Bounded text limits and highly optimized regex patterns in the `DeidDetector` package.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/etmf`
- **Verification Plan:** Verified via unit and integration test suite in `tests/test_etmf_redaction.py`.

## Amendment (2026-12-01)

Keep ordered interval filtering and redaction within Atlas's storage and ingestion ports. Redaction evidence remains scoped to the source revision.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
