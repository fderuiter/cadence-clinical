# ADR-2380: Centralized Permission-Based Authorization and Dynamic Mappings

- **ID:** ADR-2380
- **Date:** 2026-08-17
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelAuthorityPostgresTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

Also known as: ADR-097 (former number)

- Date: 2026-08-17
- Authors: @fderuiter
- Deciders: @fderuiter

---

## 1. Context & Problem Statement

The Cadence Clinical platform spans multiple services (such as eTMF, CTMS, and Quality) that require strict access controls to remain GxP-compliant and align with CDISC standards. Previously, authorization was handled using decentralized local role checks and hardcoded split roles. This caused maintenance friction, security review overhead, and made dynamic role mappings impossible to enforce systematically.

This decision implements requirements under Trace-7.

## 2. Decision Drivers & Constraints

- **GxP Auditing & Compliance:** All document states and quality transactions must have clear, centrally defined authorization constraints in line with audit log logging rules (PRD-SYS-001).
- **Maintainability & DRY:** Authorization logic should not be duplicated across microservices.
- **Dynamic Role Support:** Roles (including sponsor roles and admins) should resolve dynamically using a centralized RBAC mechanism.

## 3. Options Considered

### Option 1: Decentralized authorization in each service

- **Overview:** Keep role checks locally in eTMF, CTMS, and Quality routers.
- _**Pros:**_
  - ✅ High isolation between services.
- _**Cons:**_
  - ❌ Severe duplication of RBAC tables.
  - ❌ Risk of authorization drifts between components.

### Option 2: Centralized RBAC using dynamic permission-based mappings (Selected)

- **Overview:** Standardize on a unified role-permission schema inside `packages/security/rbac.py` and implement dynamic mappings (such as matching sponsor admin variations or mapping specific transition permissions to actions).
- _**Pros:**_
  - ✅ Single source of truth for all role permissions.
  - ✅ Simplifies access verification down to `has_permission(principal, permission)`.
  - ✅ Facilitates GxP compliance and audit log tracing.
- _**Cons:**_
  - ❌ Centralized changes can impact multiple downstream services if improperly coordinated.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Centralizing RBAC and utilizing a dynamic permission-mapping model eliminates hardcoded split-role checks and ensures strict GxP conformance across eTMF, CTMS, and Quality services.

## 5. Consequences & Trade-offs

- **Positive Impact:** Security definitions are completely centralized and easy to audit.
- **Negative Impact / Technical Debt:** Requires all services to depend on the `packages/security` shared package.
- **Mitigation Strategy:** Enforce shared dependencies and run automated test suites continuously.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security/rbac.py`, `apps/etmf/`, `apps/ctms/`, `apps/quality/`
- **Verification Plan:** Validated via unit/integration test runs in `pytest` verifying that unauthorized requests are blocked and valid roles/permissions map perfectly.

## Amendment (2026-12-01)

Current authorizer resolves effective capabilities through scoped clinical evidence. Standalone static role mappings are transitional.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
