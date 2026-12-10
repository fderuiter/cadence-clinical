# ADR-STANDARDS-20261209-atlas-tmf-classification-and-edl-completeness-semantics: Atlas TMF Cross-Channel Classification and EDL Completeness Semantics

- **ID:** ADR-STANDARDS-20261209-atlas-tmf-classification-and-edl-completeness-semantics
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Atlas
- **GxP-Impact:** ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-049, ADR-110, ADR-2193, ADR-2288, ADR-2394, ADR-2454, ADR-2512
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-049`, `ADR-110`, `ADR-2193`, and `ADR-2288` establish DIA TMF Reference Model validation, inbound email routing, AI document classification assistance, and Expected Document Lists (EDLs). Two Atlas records-governance ambiguities remain open:

- **`ATLA-AMB-708`:** Interactive uploads, inbound email/collected items, and bulk ingestion can apply different classification rules, taxonomy editions, and required metadata checks.
- **`ATLA-AMB-712`:** Exact DIA TMF taxonomy edition, EDL expectation rules, eligible document review states, effective date semantics, and completeness denominators require authoritative definition.

## 2. Decision Drivers & Constraints

- **Channel Parity:** Submitting the same valid, missing-metadata, or invalid document through interactive UI, inbound email (`ADR-110`), or bulk import must produce identical classification validation outcomes.
- **Deterministic Inspection Completeness (`ICH E6(R3)`):** eTMF/eISF completeness percentages must be reproducible at any study/site cutoff and never inflate counts using draft, rejected, or superseded documents.
- **Projection Independence (`K-TRUTH-1`, `ADR-2454`):** Re-filing a document to a different TMF zone/section/artifact updates its classification projection without mutating the immutable artifact bytes.

## 3. Options Considered

### Option 1: Channel-Specific Metadata Validation and Inclusive Completeness Counts

- **Overview:** Allow bulk/email channels to bypass required TMF fields and count any uploaded document (including drafts) toward EDL completeness.
- **Pros:**
  - ✅ Faster initial ingestion of unstructured site folders.
- **Cons:**
  - ❌ Pollutes the eTMF with unindexed files and artificially inflates inspection readiness scores.

### Option 2: Unified Pinned Taxonomy Validation Across All Channels and Approved-Only EDL Denominators (Selected)

- **Overview:** Enforce one pinned DIA TMF Reference Model edition and required metadata schema across interactive, email, and bulk channels (staging incomplete/AI-classified items in `PendingQC`), and compute EDL completeness strictly from `Approved`/`Final` artifacts against active expected slots as of the cutoff date.
- **Pros:**
  - ✅ Guarantees identical classification rigor across every ingestion channel.
  - ✅ Produces audit-defensible, reproducible study and site completeness metrics.
- **Cons:**
  - ❌ Inbound email and bulk batches with incomplete metadata require QC triage before contributing to completeness.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Unified Cross-Channel Classification (`ATLA-AMB-708`):**
  - Each study pins an explicit DIA TMF Reference Model edition (default `v3.3.1`, `ADR-049`).
  - Interactive upload, inbound email/webhook (`ADR-110`), and bulk intake all execute the same classification validator requiring `(zone, section, artifactCode, studyId, documentDate)` plus `siteId` for site-level artifacts.
  - Items missing required metadata or carrying unconfirmed AI classification proposals (`ADR-2193`) are admitted only into `Quarantined`/`PendingQC` staging and never auto-filed as `Approved`.
- **EDL Completeness Semantics (`ATLA-AMB-712`):**
  - **Denominator:** Total active, applicable EDL expected slots for the target `(studyId, optional siteId, milestone)` whose applicability window is effective on or before the UTC cutoff date (`ADR-2512`).
  - **Numerator:** Count of those expected slots satisfied by at least one artifact in `Approved` or `Final` review state whose effective `documentDate <= cutoffDate` (excluding `Draft`, `PendingQC`, `Rejected`, `Superseded`, and `Withdrawn` versions).
  - **Refiling:** Refiling updates the TMF classification projection and recomputes affected EDL slot status deterministically without altering the underlying immutable artifact hash (`ADR-2454`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates channel drift and makes Atlas eTMF/eISF completeness scores trustworthy for Assure lock-readiness and regulatory inspections.
- **Negative Impact / Technical Debt:** Bulk migration imports require explicit metadata manifests or post-import QC queues.
- **Mitigation Strategy:** Provide bulk CSV/JSON metadata manifest validation previews before import execution.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`.
- **Verification Plan:** Run identical missing, invalid, and valid document payloads through interactive, email, and bulk channels confirming identical validation outcomes, and verify EDL completeness calculations with separate study and site fixtures across cutoffs and refiling transitions.
