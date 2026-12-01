# ADR-2283: Targeted Integration with Path Isolation

- **ID:** ADR-2283
- **Date:** 2026-07-23
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Core, Blueprint
- **GxP-Impact:** Data Integrity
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

USDM integration path design requires complete physical and network level path isolation.

## Decision

We implement path isolation for targeted integration steps.

## Alternatives Considered

- Monolithic integration
- Simple environment separation

## Trade-offs

- Positive: Complete isolation and safe execution.
- Negative: Duplicate configuration overhead.

This decision implements requirements under PRD-MDR-001.

## Amendment (2026-12-01)

Retain isolation for targeted standards-integration work under authorized interfaces. Use the approved product routes and host boundaries for deployment.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
