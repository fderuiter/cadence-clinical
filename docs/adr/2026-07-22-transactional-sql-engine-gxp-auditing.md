# ADR-2277: Transactional SQL Engine with Standard GxP Auditing

- **ID:** ADR-2277
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2600
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** The module and kernel use the canonical transaction and shared GxP audit path. Current authority is recorded in [ADR-2600](2026-10-19-modules-write-through-the-kernel-command-path.md).

## Status

Superseded

Prior recorded stance

Accepted

## Context

GxP guidelines require standard, immutable and chronological database write audits.

## Decision

We enforce transactional safety with standard GxP auditing inside relational databases.

## Alternatives Considered

- Application-level logging only
- Non-transactional logging

## Trade-offs

- Positive: Immutable and legally compliant audit trails.
- Negative: Increased database write latency.

This decision implements requirements under PRD-SYS-001.
