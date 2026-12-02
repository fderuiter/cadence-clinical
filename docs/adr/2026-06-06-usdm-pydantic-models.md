# ADR-2266: USDM Pydantic Models

- **ID:** ADR-2266
- **Date:** 2026-06-06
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

USDM models are represented as Pydantic v2 domain models for schema validation.

## Decision

USDM models are represented as Pydantic v2 domain models for schema validation.

## Alternatives Considered

- Direct dict manipulation
- Pydantic v1

## Trade-offs

- Positive: Fast, robust validation.
- Negative: Performance overhead.

This decision implements requirements under PRD-MDR-001.
