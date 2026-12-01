# ADR-2396: Ticket Read Audit Policy and Paginated Audit Log Retrieval

- **ID:** ADR-2396
- **Date:** 2026-08-23
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Workspace
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Tickets/TicketPersistenceAndAuditPostgresTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

Also known as: ADR-099 (former number)

> [!NOTE]
> Partly superseded by [ADR-2610](2026-10-15-scaffold-services-become-modules-merge-or-are-deleted.md): tickets runs as a module in the composition host instead of a separate service (#5377). The feature decisions below stand.

- **Authors:** @jules
- **Deciders:** @jules

---

## 1. Context & Problem Statement

Under FDA 21 CFR Part 11 and clinical trial GxP requirements, all security-sensitive and record-access events within helpdesk ticketing operations must be auditable. In addition to write mutations, read events (such as viewing a ticket, listing tickets, viewing ticket comments, or listing the ticket audit trail logs) must be tracked within the append-only `TicketAuditLog` ledger to preserve complete chain-of-custody.

This decision implements security and compliance requirements under PRD-SYS-001.

However, logging every read event results in a growing audit trail. Returning the full list of audit logs in a single unpaginated API request could lead to performance bottlenecks, high memory consumption, and potential denial-of-service vectors as the system ages.

## 2. Decision Drivers & Constraints

- **Driver 1:** 21 CFR Part 11 compliance requiring self-auditing entries for ticket read, comment view, and audit log list operations.
- **Driver 2:** Hardening of security and authorization across read paths to ensure site-scoped users only query details relevant to their assigned sites.
- **Driver 3:** Robust system performance by putting hard limits on the response sizes of audit trails.

## 3. Options Considered

### Option 1: Unbounded Full-Table Retrieval with Self-Auditing

- _**Pros:**_ Simpler implementation.
- _**Cons:**_ Memory exhaustion, high network load, and poor query performance as ledger records scale.

### Option 2: Paginated and Bounded Retrieval with Self-Auditing

- _**Pros:**_ Highly scalable, supports fine-grained time-range filtering (`start_time` and `end_time`), enforces strict request bounds (e.g. `limit` parameter gated to `[1, 250]`), and complies with GxP auditability.
- _**Cons:**_ Client consumers must adapt to structured `PaginatedTicketAuditLogResponse` paging envelopes.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Implementing paginated, bounded retrieval ensures the platform can support heavy helpdesk operations without performance degradation, while strictly adhering to Part 11 compliance by retaining the self-audited logging behavior for list operations.

## 5. Consequences & Trade-offs

- **Security & Compliance:** Site-scoped roles (CRC, Investigator, CRA, Monitor, External Monitor) can only fetch audit logs corresponding to their site-assigned parent tickets.
- **Ledger Discovery:** The self-audit list log entry is written _before_ executing the paginated count and retrieval queries. This guarantees that the caller's own query event is immediately discoverable within the returned dataset.
- **API Uniformity:** Mirroring the pagination pattern used in the eTMF audit log allows for a consistent client integration design across all Cadence microservices.

## 6. Implementation & Verification

- **Affected Files:** `apps/tickets/main.py`, `tests/test_tickets_service.py`
- **Verification Plan:** Verified via integration tests checking page boundaries, invalid parameter handling (422), inclusive time-range filters, and site-scoped access control.

## Amendment (2026-12-01)

Keep bounded audit log retrieval and scope checked access to operational tickets in Workspace.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
