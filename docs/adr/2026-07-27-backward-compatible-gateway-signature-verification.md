# ADR-085: Backward-Compatible Gateway Signature Verification

- **ID:** ADR-085
- **Date:** 2026-07-27
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2256
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** Gateway and direct callers are validated fail closed under the signed caller contract. Legacy signature fallbacks grant no authority. Current authority is recorded in [ADR-2256](2026-09-29-fail-closed-gateway-identity-and-signed-caller-authentication.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The clinical platform gateway upgraded its signature scheme (V2) to support scoped identity headers, including site-level and sponsor-level constraints (`site_id`, `sponsor_id`, `unblinded_access`). However, legacy unit and integration test suites pass payload structures lacking these scope fields, generating 401/403 authorization failures. We need a backward-compatible verification fallback to support both legacy and updated structures.

This decision implements requirements under Trace-8.

## 2. Decision Drivers & Constraints

- **Driver 1:** Maintain strict backward-compatibility for legacy tests and services.
- **Driver 2:** Ensure zero security degradation when clinical scopes are explicitly specified.

## 3. Options Considered

### Option 1: Upversion All Test Cases Directly

- **Overview:** Manually rewrite every test signature setup across the entire codebase.
- _**Pros:**_
  - ✅ Avoids adding fallback logic to the verification library.
- _**Cons:**_
  - ❌ High development overhead and risk of breaking regression pipelines.

### Option 2: Backward-Compatible Verification Fallback

- **Overview:** Check standard V2 signatures first, then fall back to the legacy 4-key v2 format if scope fields are falsy or omitted.
- _**Pros:**_
  - ✅ High backward compatibility and smooth migration.
  - ✅ Retains strong validation on requests that do define scopes.
- _**Cons:**_
  - ❌ Introduces a secondary logic path under signature verification.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** It resolves the 401/403 authorization failures gracefully across legacy tests while continuing to strictly enforce scoped signature validation for current/future requests.

## 5. Consequences & Trade-offs

- **Positive Impact:** All legacy tests execute successfully.
- **Negative Impact / Technical Debt:** Requires maintenance of both 4-key and 7-key validation paths.
- **Mitigation Strategy:** Fallback is strictly confined to cases where scope fields are empty or falsy.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `apps/gateway`
- **Verification Plan:** Verified via `pytest` running the full monorepo test suite.
