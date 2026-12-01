# ADR-2284: Code Formatting and Style Standardization

- **ID:** ADR-2284
- **Date:** 2026-07-24
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** ADR-2509
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> Superseded on 2026-12-01 by [ADR-2509](2026-11-24-retire-remaining-python-references-and-scanner-residue.md). Python and Ruff tooling were retired in favor of the native .NET and frontend verification toolchain.

## Status

Superseded

Historical status: Accepted

## Context

As part of the continuous integration (CI) and GxP validation pipeline alignment for the Cadence Clinical Platform, we identified inconsistencies in code style, unused imports, and multi-line formatting across several modules, including database helpers under `apps/execution/database/`.

## Decision

We decided to enforce repository-wide linting and code style formatting using `ruff`. This includes organizing imports and standardizing quote types and indentation across both transactional and eTMF microservices to ensure code-base maintainability and clean validation sweeps.

## Alternatives Considered

- **Maintaining unformatted legacy configurations:** This leads to CI linting and formatting step failures, which blocks merge pipelines.
- **Ignoring python style rules in database modules:** This creates inconsistent readability standards and violates GxP quality gates.

## Trade-offs

- **Positive:** Standardized clean codebase with 100% ruff compliance and improved readability.
- **Negative:** Minor line diffs in database files that trigger architectural check rules, which are resolved by documenting this decision.

This decision implements requirements under Trace-7.
