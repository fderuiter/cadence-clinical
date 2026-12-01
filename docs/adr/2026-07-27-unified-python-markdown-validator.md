# ADR-2292: Unified Python-based Documentation Validator

- **ID:** ADR-2292
- **Date:** 2026-07-27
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
  Also known as: ADR-104 (former number)

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

> [!NOTE]
> Superseded on 2026-12-01 by [ADR-2509](2026-11-24-retire-remaining-python-references-and-scanner-residue.md). Python and Ruff tooling were retired in favor of the native .NET and frontend verification toolchain.

## 1. Context & Problem Statement

Our documentation validation pipeline was previously fragmented across two separate environments: a Node.js tool (`check-links.js`) and a Python tool (`validate_markdown.py`). This fragmentation led to inconsistent parsing behaviors, high maintenance overhead, and frequent false-positive build failures. Specifically, developers experienced pipeline blockers when using dummy file paths in code examples or placeholder links within commented-out sections, as the legacy tools lacked the context-aware parsing necessary to ignore them.

This decision implements requirements under Trace-1.

## 2. Decision Drivers & Constraints

- **Driver 1:** Eliminate false positives: Code blocks and multi-line HTML comments are parsed out and bypassed during path validation.
- **Driver 2:** Increase velocity: Pre-flight checks and pipeline runs execute entirely offline and complete in under 5 seconds, providing immediate feedback during local development.
- **Driver 3:** Simplify maintenance: Retiring the duplicate Node.js script cuts down on project dependencies and unifies our validation rules under GxP documentation practices (PRD-SYS-001).

## 3. Options Considered

### Option 1: Fragmented Node.js and Python Validators

- **Overview:** Retain both `check-links.js` and `validate_markdown.py`.
- _**Pros:**_
  - ✅ No immediate migration effort needed.
- _**Cons:**_
  - ❌ Inconsistent parsing behavior and duplicate code maintenance.
  - ❌ Frequent false positives in CI.

### Option 2: Unified Python-based Documentation Validator

- **Overview:** Retire `check-links.js` and consolidate all markdown validation, link checks, and command execution dry-runs into an upgraded `validate_markdown.py`.
- _**Pros:**_
  - ✅ Single parser and ruleset, offline-ready, handles block-level comments and code block escaping.
  - ✅ Consistent and reliable local and CI execution.
- _**Cons:**_
  - ❌ Migration cost of updating workflows and pre-commit hooks.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Consolidating all documentation validation rules into a single Python linter improves developer velocity, removes maintenance overhead of Node dependencies, and provides stable offline validation.

## 5. Consequences & Trade-offs

- **Positive Impact:** Offline execution under 1.5 seconds, cleaner codebase, no more legacy Node dependency for links checking.
- **Negative Impact / Technical Debt:** Requires keeping `validate_markdown.py` synchronized with new subcommands and structures.
- **Mitigation Strategy:** Added comprehensive testing to `tests/test_markdown_validator.py` to ensure parser robustness.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `.github/workflows/ci.yml`, `package.json`, `.pre-commit-config.yaml`
- **Verification Plan:** Verified via `uv run python scripts/validate_markdown.py` and unit tests in `tests/test_markdown_validator.py`.
