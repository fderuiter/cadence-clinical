# ADR-2268: Audit Log Design

- **ID:** ADR-2268
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2449
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** Clinical commands and their evidence are committed through the kernel pipeline with attributable per-tenant audit. Current authority is recorded in [ADR-2449](2026-09-29-kernel-command-pipeline-transactional-write-set-and-per-tenant-audit-chain.md).

## Status

Superseded

Prior recorded stance

Accepted

## Context

Tracing study designers' and site investigators' actions requires a coherent central log design.

## Decision

We design a unified audit log specification mapping both gateway and database mutations.

## Alternatives Considered

- Separate application and database log streams
- Third-party log collectors only

## Trade-offs

- Positive: Single source of truth for all forensic tracing.
- Negative: Increased complexity in audit log serialization.

This decision implements requirements under Trace-1.
