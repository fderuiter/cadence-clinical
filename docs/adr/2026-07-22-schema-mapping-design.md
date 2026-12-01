# ADR-2275: Schema Mapping Design

- **ID:** ADR-2275
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Blueprint, Core
- **GxP-Impact:** USDM/DDF
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelProtocolVersionPostgresTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

## Status

Amended

Prior recorded stance

Accepted

## Context

USDM structures require reliable transformation mappings into OpenRosa clinical representation.

## Decision

We enforce a bidirectional unified schema mapping protocol for clinical data conversion.

## Alternatives Considered

- Single-direction transformers
- Manual JSON path extraction

## Trade-offs

- Positive: Guaranteed lossless round-trips.
- Negative: High initial configuration complexity.

This decision implements requirements under PRD-SYS-001.

## Amendment (2026-12-01)

Bidirectional mappings operate over versioned canonical USDM snapshots. Preserve mapping provenance through Core contracts.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
