# ADR-2341: Global Prettier Formatting and Pre-commit Checks

- **ID:** ADR-2341
- **Date:** 2026-08-05
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Workspace, Core
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

## Status

Amended

Prior recorded stance

Accepted

## Context

To ensure code style consistency across the entire monorepo, formatting rules must be strictly and automatically enforced. Previously, frontend files, styles, JSON schemas, and markdown documents were not consistently formatted, leading to unnecessary formatting diffs in pull requests. We need a reliable mechanism to enforce global formatting rules before code is committed.

## Decision

We decided to add automated Prettier validation hooks targeting `.json`, `.css`, and `.md` files alongside Ruff formatting in `.pre-commit-config.yaml` and a global formatting script in `package.json`. Additionally, we shield third-party assets and dynamically generated OpenAPI specs via `.prettierignore`.

This decision implements requirements under Trace-7.

## Alternatives Considered

- Rely on developers to format their files using IDE configurations or manual CLI commands, leading to inconsistent results and frequent formatting violations in pull requests.

## Trade-offs

- **Positive:** All JSON, CSS, and Markdown documentation are globally compliant and automatically validated on commit.
- **Negative:** Minor line diffs and a slight increase in local commit time.

## Amendment (2026-12-01)

Prettier remains the format gate for repository-managed frontend and document files. Native .NET formatting gates replace Ruff for clinical runtime code.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
