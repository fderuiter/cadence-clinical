# ADR-2269: Database Shadow Triggers

- **ID:** ADR-2269
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** ADR-2541
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** The shared GxP interceptor and regulated relation protections replace the legacy shadow-table write design. Current authority is recorded in [ADR-2541](2026-09-30-consolidate-gxp-audit-interceptor-on-database-package.md).

## Status

Superseded

Prior recorded stance

Accepted

## Context

All relational mutations must be captured with complete field histories automatically.

## Decision

We utilize database shadow triggers to transparently audit mutations.

## Alternatives Considered

- Application middleware audit logs
- Polling changes via cron

## Trade-offs

- Positive: Guaranteed capture of all SQL mutations.
- Negative: DB level trigger maintenance overhead.

This decision implements requirements under Trace-1.
