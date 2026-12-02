# ADR-2288: Data-Driven Expected Document Lists (EDLs) & Completeness Tracking

- **ID:** ADR-2288
- **Date:** 2026-07-25
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Atlas
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3)
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

## Status

Amended.

## Context

The electronic Trial Master File (eTMF) requires a robust validation mechanism to ensure all essential regulatory documents are archived before transitioning to key study milestones (e.g., INITIATION, CONDUCT, CLOSEOUT).
Previously, the platform checked completeness using hardcoded rules and milestone mappings. This rigid approach made it extremely difficult to adapt expectations to specific sites or custom protocol timelines without code changes, posing compliance and validation overhead.

## Decision

Introduce an `ExpectedDocument` model in the relational/SQLite store with indexed fields and Part 11 audit trails, alongside list/CRUD APIs.
This establishes a compliant, scalable, and fully configurable backbone that completely replaces hardcoded logic. By indexing keys like `study_id`, `site_id`, and `milestone`, performance is maintained, and site-scope expectations are combined dynamically during completeness checking.

## Alternatives Considered

### Option 1: Retain Hardcoded Ladder

Hardcode the expectations as Python dictionaries within the main service file.

- ❌ Violates data-driven principles; requires code changes for any configuration modification.
- ❌ No support for site-specific requirements or dynamic user-defined expectations.

### Option 2: Data-Driven EDL Reference Database Model (Selected)

Introduce an `ExpectedDocument` model and API.

## Trade-offs

### Pros

- ✅ Greater developer velocity, easier clinical configuration management, and instant compliance checking on milestone transitions.
- ✅ Site-scope resolution combines study-scope and site-scope expectations seamlessly.
- ✅ Fully compliant with Part 11 auditing by tracking change justifications and incremental versions on expectations themselves.

### Cons

- ❌ Slightly higher query complexity during completeness evaluations. Added database table and CRUD routes requiring RBAC security to prevent unauthorized definition changes.
- ❌ Mitigated by inline RBAC checks blocking inspector roles from mutating EDL rows, and the system logging every EDL mutation (`EDL_UPDATE`) or view (`EDL_VIEW`, `COMPLETENESS`) action to the immutable TMFAuditLog.

This decision implements requirements under Trace-4.

## Amendment (2026-12-01)

Keep configurable expected-document lists, immutable quality review transitions and validated reference taxonomy. Atlas owns its workflows and audit metadata in its PostgreSQL schema.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
