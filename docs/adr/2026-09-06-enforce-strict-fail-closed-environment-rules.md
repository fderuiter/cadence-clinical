# ADR-2433: Enforce Strict Fail-Closed Environment Rules and Narrow Scanner Exclusions

- **ID:** ADR-2433
- **Date:** 2026-09-06
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.UnitTests/Packages/ServiceOptionsStartupValidationTests.cs
  Also known as: ADR-120 (former number)

- **Authors:** @jules
- **Deciders:** @engineering-lead, @quality-officer

---

## 1. Context & Problem Statement

Previously, our automated security scanner globally bypassed any lines of code containing environment variable lookups (like `os.getenv` or `os.environ`). This introduced a critical security blind spot, potentially allowing hardcoded fallback secrets to bypass detection and slip into production environments unnoticed.
To achieve GxP and 21 CFR Part 11 compliance, we must guarantee that all cryptographic signatures and service integrations rely strictly on secure, environment-specific secrets rather than silent static fallbacks.

This addresses the security and compliance requirements outlined in PRD-SYS-001.

## 2. Decision Drivers & Constraints

- **Driver 1:** Enforce robust security practices.
- **Driver 2:** Achieve GxP and 21 CFR Part 11 compliance.
- **Driver 3:** Eliminate security blind spots in static scanning pipelines.

## 3. Options Considered

### Option 1: Global Bypass of Environment Lookups

- **Overview:** Maintain the legacy global skip logic in security scans.
- _**Pros:**_
  - ✅ Simplifies setup for local development.
- _**Cons:**_
  - ❌ Major security risk of hardcoded fallbacks slipping through.

### Option 2: Fail-Closed Architecture and Narrow Scanner Exclusions

- **Overview:** Remove global scan skip, implement a "Hardcoded Environment Fallback" regex rule, and enforce startup-level RuntimeError validation for missing variables.
- _**Pros:**_
  - ✅ Eliminates security blind spots.
  - ✅ Guarantees production environments cannot start with default hardcoded secrets.
- _**Cons:**_
  - ❌ Requires explicit bypass annotations for test scenarios.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Choosing Option 2 aligns directly with the mandatory security standards and ensures strict adherence to PRD-SYS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Secure, robust secrets management and improved scanner accuracy.
- **Negative Impact / Technical Debt:** Requires using `# pragma: allowlist secret` for legitimate fallback tests or mock configuration setups.
- **Mitigation Strategy:** Document the allowed bypasses in development guides.

## 6. Implementation & Verification

- **Affected Repositories / Services:** Gateway Service, Study Designer, Security packages.
- **Verification Plan:** Verified through automated tests inside `tests/test_compliance_security.py` and pre-commit hooks.

## Amendment (2026-12-01)

Keep fail-closed source and public bundle checks. Current native C# scanners and the registered baseline define exclusions.

See the [product taxonomy and roadmap](platform/2026-12-01-product-taxonomy-and-branding.md).
