# ADR-255: Clean up duplicate security entries in rbac configuration

- **ID:** ADR-255
- **Date:** 2026-08-03
- **Last-Revised:** 2026-12-01
- **Status:** Deprecated
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Deprecated on 2026-12-01.** Historical cleanup of a retired static permission structure. Current clinical authorization derives from Core evidence and caller scope.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

In previous development iterations, the RBAC configuration map `ROLE_PERMISSIONS` in `packages/security/rbac.py` accumulated duplicate dictionary keys for several roles (such as duplicate `"soa"` keys). In Python, duplicate keys in a dictionary literal are overwritten, but they create static analysis noise, linter warnings, and confusion during security audits.

## 2. Decision Drivers & Constraints

- Ensure clean static analysis and zero linter warnings.
- Maintain complete backward compatibility of the centralized permission system.
- Business/GxP requirement (PRD-SYS-001)

## 3. Options Considered

### Option 1: Clean up duplicate entries directly by removing duplicated keys and standardizing formatting (Selected).

- **Overview:** Clean up duplicate entries directly by removing duplicated keys and standardizing formatting (Selected).
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Maintain duplicate keys with static analysis suppression comments (Rejected - leads to architectural debt).

- **Overview:** Maintain duplicate keys with static analysis suppression comments (Rejected - leads to architectural debt).
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option 1 because it removes redundant duplicate entries directly and simplifies security configuration audits while ensuring complete maintainability of RBAC rules.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- Positive: Clear operational boundaries, simplified audits, and error-free static analysis.
- Negative: Requires updating the codebase's permission dictionary structure.

## 6. Implementation & Verification

- Target files/packages modified: `packages/security/rbac.py`.
- Verification: Verified that all unit tests and permission checks pass without issue.
