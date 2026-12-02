# ADR-2267: API-First Validation and USDM Integration

- **ID:** ADR-2267
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Blueprint
- **GxP-Impact:** USDM/DDF
- **Supersedes:** None
- **Superseded-By:** ADR-2473
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Canonical study design and USDM v4 ingestion follow the typed, versioned protocol import boundary. See [ADR-2473](2026-09-30-usdm-4-import-into-the-protocol-design.md).

## Status

Superseded.

## Context

Cadence Clinical's study design ingestion and validation previously relied on a tightly coupled, database-driven process using a legacy placeholder model. This legacy approach silently truncated rich clinical study setup data and required direct database (Neo4j) coupling to query and validate data, which caused brittle integrations, maintenance overhead, and downtime.

## Decision

We are transitioning to a decoupled, API-first validation approach and integrating the official CDISC USDM standard package.

1. **Official USDM Adoption (`usdm==0.65.0`)**: Instead of maintaining custom, error-prone parser models, we have integrated the official CDISC USDM Python library. This guarantees high-fidelity parsing of complex nested structures (including Study, StudyVersion, Epochs, Arms, and Timelines) without dropping critical clinical fields.
2. **Removing Direct Database (Neo4j) Coupling**: We removed the Neo4j driver initialization process on startup in the designer application. Moving validation to the API layer decouples Cadence from the underlying data store of the external registry, significantly improving system boundaries and reliability. The differences endpoint has also been transitioned away from direct database coupling.
3. **API-Driven On-Demand Validation**: The alignment validation engine now dynamically retrieves nested study definitions via the `/usdm/v4` HTTP endpoints, utilizing `httpx.AsyncClient` with strict timeouts.

## Alternatives Considered

- **Maintaining custom parser models**: This was rejected because maintaining parity with the evolving CDISC USDM standard would require significant ongoing manual effort and risk data truncation.
- **Keeping direct Neo4j database coupling**: This was rejected because it violates architectural boundaries and makes the system brittle and heavily dependent on the external registry's internal data store rather than its API.

## Trade-offs

- **Positive**: 100% schema validation without direct database queries, elimination of data truncation errors, cleaner architecture, and improved reliability.
- **Negative**: Adds a network dependency on the external registry's HTTP endpoints for validation, meaning validation is subject to potential latency or network errors.

This decision implements requirements under PRD-MDR-001.
