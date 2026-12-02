# ADR-2440: Site Compliance Cache and Transition Gating

- **ID:** ADR-2440
- **Date:** 2026-09-11
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Atlas
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Ctms/CtmsStudySiteScopePostgresTests.cs
  Also known as: ADR-2162 (former number)

- **Authors:** @jules
- **Deciders:** @jules

---

## 1. Context & Problem Statement

To coordinate and track site operational milestones safely, the CTMS and execution services require a mechanism to determine whether a site is compliant based on the status of required documents approved in the eTMF. Direct dynamic query of the eTMF status can be expensive and prone to transient failures. Therefore, we require a cached, event-driven site compliance cache and transition gating mechanism.

This implements the requirements under PRD-CTMS-001.

## 2. Decision Drivers & Constraints

- **Driver 1:** Need to ensure site milestone transitions are gated on eTMF compliance.
- **Driver 2:** Performance efficiency by caching compliance status instead of querying the eTMF dynamically on every check.
- **Driver 3:** Compliance with 21 CFR Part 11 auditing on status changes.

## 3. Options Considered

### Option 1: Dynamic Querying of eTMF

- **Overview:** Query the eTMF database directly on every transition check.
- _**Pros:**_
  - ✅ Real-time data consistency.
- _**Cons:**_
  - ❌ Heavy database load and increased latency during milestone transitions.

### Option 2: Event-Driven Site Compliance Cache (Selected)

- **Overview:** Cache the compliance status of sites and update the cache based on eTMF document approval events.
- _**Pros:**_
  - ✅ Fast retrieval times.
  - ✅ Reduced system coupling and direct isolation of execution microservice database operations.
- _**Cons:**_
  - ❌ Requires a mechanism to keep the cache in sync.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Choosing Option 2 balances performance and system isolation while satisfying the operational site tracking and compliance gating constraints outlined in PRD-CTMS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Retrieval of compliance status is instant and milestone gating has low latency.
- **Negative Impact / Technical Debt:** Eventual consistency window for the cache sync must be kept small.
- **Mitigation Strategy:** Automated compliance triggers keep the status up to date on any document approval event.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/execution/`, `apps/web/`
- **Verification Plan:** Verified through unit and integration testing inside `apps/execution/tests/test_execution_compliance.py`.

## Amendment (2026-12-01)

Atlas and Folio retain their scoped monitoring and site workflows. Core is authoritative for current grants, signatures and effective clinical evidence. Direct calls to retired service boundaries describe the earlier deployment.

See the [product taxonomy and roadmap](platform/2026-12-01-product-taxonomy-and-branding.md).
