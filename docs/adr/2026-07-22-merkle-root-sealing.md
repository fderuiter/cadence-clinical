# ADR-2272: Merkle Root Sealing

- **ID:** ADR-2272
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelOutboxAndSealingPostgresTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

## Status

Amended

Prior recorded stance

Accepted

## Context

E-signatures and block logs must be protected from local tamper modifications.

## Decision

We seal block logs with a Merkle root verification pattern.

## Alternatives Considered

- Simple hash chaining
- Centralized timestamps

## Trade-offs

- Positive: High security, easy audit validation.
- Negative: Additional computation cost per transaction.

This decision implements requirements under PRD-SYS-001.

## Amendment (2026-12-01)

Merkle sealing remains required for Core clinical evidence. The kernel command writer owns the per-tenant chain and its sealing checkpoints.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
