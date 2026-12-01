# ADR-133: Upgrade Environments to Python 3.12

- **ID:** ADR-133
- **Date:** 2026-07-31
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-31-upgrade-environments-to-python-312.md
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** ADR-2443
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** The Python-specific runtime and its associated tooling were retired with the .NET 10 baseline. See [ADR-2443](2026-09-25-decommission-legacy-python-services-and-default-dotnet10-runtime.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Currently, developers build and test code locally using Python 3.11, while the production environment, operations pipelines, and deployment runtimes utilize Python 3.12. This environment divergence introduces several critical risks:

- **Silent runtime bugs** caused by minor syntax or dependency deviations.
- **Bypassed environmental verifications** during local testing.
- **Compliance drift** in regulatory validation reports (specifically GxP Installation Qualification).

By standardizing all workspaces, build pipelines, and container execution environments on a unified Python 3.12 baseline, we eliminate environment drift, ensure absolute functional parity across the lifecycle, and streamline compliance audits. This traces to requirement (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- Eliminate operational environment drift between local dev and cloud production runtimes.
- Ensure absolute functional parity and compliance verification in GxP Installation Qualification (PRD-SYS-001).
- Maintain simple and deterministic build environments utilizing modern packaging standards (e.g., uv).

## 3. Options Considered

### Option 1: **Option A (Selected):** Standardize all development environments, dependency specifications, Docker bases, and GitHub Actions workflows on Python 3.12.

- **Overview:** **Option A (Selected):** Standardize all development environments, dependency specifications, Docker bases, and GitHub Actions workflows on Python 3.12.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: **Option B (Alternative):** Maintain the dual 3.11/3.12 support, exposing the project to environmental drift and manual GxP compliance overhead.

- **Overview:** **Option B (Alternative):** Maintain the dual 3.11/3.12 support, exposing the project to environmental drift and manual GxP compliance overhead.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option A because it completely eliminates environment drift, fulfills GxP integrity requirements (PRD-SYS-001), and aligns our developer environment with production runtimes.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- Positive: Full parity between development, testing, staging, and production runtimes.
- Positive: Direct dynamic compliance and verification for GxP IQ reports.
- Negative: Developers must have Python 3.12 installed locally.

## 6. Implementation & Verification

- Target files/packages modified: `pyproject.toml`, `package.json`, `Makefile`, `.python-version`, `.github/workflows/ci.yml`, `.github/workflows/project-automation.yml`, `docker/Dockerfile`.
- Verification tests added or updated under `apps/gateway/tests/test_gateway_compliance.py` to assert a minimum Python runtime version of `>= (3, 12)`.
