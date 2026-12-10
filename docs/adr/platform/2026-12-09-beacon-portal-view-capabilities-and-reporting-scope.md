# ADR-PLATFORM-20261209-beacon-portal-view-capabilities-and-reporting-scope: Beacon Portal Capability Views and Tier 1 Operational Reporting Boundary

- **ID:** ADR-PLATFORM-20261209-beacon-portal-view-capabilities-and-reporting-scope
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** platform
- **Scope:** Beacon
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2217, ADR-2386, ADR-2389, ADR-2410, ADR-2538, ADR-2548, ADR-2590, ADR-2657, ADR-2667
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2657`, `ADR-2538`, and `ADR-2389` establish shared participant portal primitives, unbacked-action guards, and encrypted offline storage, while `ADR-2548` and `ADR-2590` enforce RLS and visible-only counts. Two Beacon product-boundary ambiguities remain open:

- **`BEAC-AMB-708`:** Configurable participant navigation, task, and device views require explicit behavior across enabled, disabled, and temporarily unavailable states, including callback authority and recovery.
- **`BEAC-AMB-711`:** Operational reporting covers scoped roster, consent history, participant progress, and restricted answer retrieval, whereas population-level reporting, aggregation disclosure controls, governed bulk export, and analytics lack an approved Tier 1 capability boundary.

## 2. Decision Drivers & Constraints

- **Fail-Closed Public Edge (`Cadence.Beacon.Portal`, `ADR-2667`):** Disabled or unconsented participant modules must be enforced at both the API edge and navigation manifest—never hidden solely by client CSS/routes.
- **Offline Continuity (`ADR-2389`):** Transient backend unavailability must degrade gracefully without discarding encrypted local draft responses.
- **Privacy & Blinding Protection (`ADR-2590`, `ADR-2386`, `ADR-2410`):** Population-level aggregates and bulk exports carry small-cell re-identification and unblinding risks that must not be exposed without a dedicated de-identification policy.

## 3. Options Considered

### Option 1: Client-Configured Portal Menus and Ad-Hoc Population Exports

- **Overview:** Toggle portal views via static frontend feature flags and allow staff users to export aggregate study CSVs directly from Beacon.
- **Pros:**
  - ✅ Quick to wire for demo scenarios.
- **Cons:**
  - ❌ Allows direct API calls to disabled capabilities and risks small-cell privacy/blinding disclosures.

### Option 2: Server-Signed Capability Manifest with Graceful Degradation and Strict Tier 1 Operational Reporting Scope (Selected)

- **Overview:** Drive `Cadence.Beacon.Portal` navigation, task, and device views from a server-signed capability manifest enforced at the API edge (with accessible degraded-mode banners on outage); bound Tier 1 Beacon reporting strictly to site/study-scoped operational views and explicitly defer population analytics and governed bulk export behind a future privacy/de-identification gate.
- **Pros:**
  - ✅ Guarantees fail-closed enforcement for disabled modules and predictable recovery on dependency outage.
  - ✅ Prevents unapproved population disclosure or bulk export leakage in Tier 1.
- **Cons:**
  - ❌ Population analytics and bulk exports remain unavailable in Beacon until explicitly qualified under privacy disclosure rules.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Configurable Portal Views (`BEAC-AMB-708`):**
  - `Cadence.Beacon.Portal` renders navigation tabs, eCOA task modules, and connected-device views exclusively from a signed, session-bound server capability manifest derived from the participant's active study configuration, enrollment, and consent state (`ADR-2217`, `ADR-2667`).
  - **Enabled:** Rendered and accessible with route-query synchronization (`ADR-2657`).
  - **Disabled:** Omitted from portal navigation and rejected fail-closed (`403`/`404`) at the API and callback edge.
  - **Unavailable:** Renders an accessible degraded-status banner (`ADR-2538`) with explicit retry controls while preserving encrypted local offline drafts (`ADR-2389`) until connectivity/dependency recovery.
- **Tier 1 Operational Reporting Scope (`BEAC-AMB-711`):**
  - Tier 1 Beacon reporting is strictly limited to authorized, RLS-scoped operational views (`ADR-2548`, `ADR-2590`): site/study roster, consent/re-consent audit history, participant task completion progress, and individually permission-gated answer retrieval.
  - Population-level statistical reporting, cross-site small-cell aggregations, governed bulk exports, and general analytics are **out of Tier 1 Beacon scope** and blocked unless explicitly enabled under a ratified de-identification, small-cell suppression, and blinding-protection policy (`ADR-2386`, `ADR-2410`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Locks down the public participant portal surface and prevents premature exposure of unvalidated population analytics or bulk exports.
- **Negative Impact / Technical Debt:** Sponsors requesting aggregate eCOA exports must use governed Core/Folio/CDISC export pipelines rather than ad-hoc Beacon reporting.
- **Mitigation Strategy:** Enforce explicit route/permission denials for disabled modules and document the Tier 1 reporting boundary in the Beacon portal charter.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/`, `platform/host/Cadence.Beacon.Portal/`, `apps/subject-portal/`.
- **Verification Plan:** Exercise enabled, disabled (direct API/callback denial), and dependency-unavailable portal states with offline draft recovery, and verify operational report endpoints enforce strict site/study RLS and visible-only counts with zero population/bulk-export bypasses.
