# ADR-COMPLIANCE-20261213-core-regulatory-applicability-control-mapping-and-pre-deployment-gate: Core Regulatory Applicability Matrix, Control Mapping, and Pre-Deployment Verification Gate

- **ID:** ADR-COMPLIANCE-20261213-core-regulatory-applicability-control-mapping-and-pre-deployment-gate
- **Date:** 2026-12-13
- **Last-Revised:** 2026-12-13
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-098, ADR-2490, ADR-COMPLIANCE-20261209-atlas-retention-legal-hold-and-regulatory-applicability, ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation, ADR-PLATFORM-20261212-unified-kernel-runtime-governance
- **Enforced-By:** tests/architecture/RegulatoryComplianceMappingTests.cs, packages/cli/src/Commands/GxPComplianceCommands.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001` and `CORE-NFR-701`, Cadence Core provides technical controls for immutable hash-chained audit trails, keyed 21 CFR Part 11 electronic signatures, pseudonymized identity vaults, asymmetric protected export signing, and multi-schema disaster recovery. However, `CORE-AMB-713` remained open because regulatory and privacy applicability depends on intended use, deployment boundary, jurisdiction, and controlling standard revisions. Without a machine-verified, owner-approved control-mapping matrix and an automated pre-deployment gate, regulated deployments risk making unqualified compliance claims or drifting from verified technical evidence.

## 2. Decision Drivers & Constraints

- **Explicit Intended-Use & Jurisdictional Scope (`CORE-NFR-701`):** Every regulatory and privacy framework (`21 CFR Part 11`, `EU Annex 11`, `ALCOA+`, `ICH E6(R3)`, `FDA CSA`, `GDPR`, `HIPAA`, `SOC 2`) must declare applicability (`Applicable`, `Conditional`, or `NotApplicable`), controlling revision, intended-use boundary, accountable owner, and approval metadata.
- **Evidence-Backed Control Mapping:** Every mapped control must cite concrete repository `code_evidence` and `test_evidence` paths verified to exist at build/CI time—eliminating stale prose assertions.
- **Fail-Closed Pre-Deployment Gate:** Regulated release pipelines must be able to run a single offline, DB-free CLI verification command (`cadence gxp compliance verify`) that exits non-zero whenever a required framework is missing, unapproved, lacks an accountable owner, contains broken evidence links, or records a deviation without rationale and compensating controls.
- **Zero Clean-Room Baseline Mutation:** Regulatory governance artifacts live in `docs/compliance/` and `docs/adr/compliance/` without modifying `docs/clean-room-baseline/**`.

## 3. Options Considered

### Option 1: Static Prose Compliance Table in SDLC Markdown

- **Overview:** Maintain a narrative compliance table inside `docs/SDLC/05_Security_Compliance_Audit_Spec.md` reviewed manually before releases.
- **Pros:**
  - ✅ Fast to author initially.
- **Cons:**
  - ❌ Cannot be verified automatically by CI or release gates; file paths and control mappings drift silently.
  - ❌ Does not enforce structured owner approval or deviation rationale fields.

### Option 2: Machine-Validated Regulatory Applicability Matrix + Architecture Tests + CLI Pre-Deployment Gate (Selected)

- **Overview:** Publish a canonical JSON matrix (`docs/compliance/regulatory-applicability-matrix.json`) governed by a formal JSON Schema (`docs/compliance/regulatory-applicability-matrix.schema.json`), enforce structural and evidence-path integrity in CI via `tests/architecture/RegulatoryComplianceMappingTests.cs`, and provide an offline Native AOT CLI pre-deployment gate (`cadence gxp compliance verify`).
- **Pros:**
  - ✅ Guarantees 100% coverage of all 8 frameworks (`21 CFR Part 11`, `EU Annex 11`, `ALCOA+`, `ICH E6(R3)`, `FDA CSA`, `GDPR`, `HIPAA`, `SOC 2`) with verified repository evidence paths.
  - ✅ Provides an auditable, deterministic pre-deployment release gate (`--json` supported) suitable for CI/CD and inspection packages.
  - ✅ Resolves `CORE-AMB-713` with explicit accountable ownership, approval timestamps, and deviation governance.
- **Cons:**
  - ❌ Refactoring or moving cited evidence files requires updating `docs/compliance/regulatory-applicability-matrix.json` in the same PR.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Canonical Applicability Matrix (`CORE-AMB-713`):**
  - `docs/compliance/regulatory-applicability-matrix.json` is the single authoritative source of truth for Cadence Core regulatory and privacy applicability across all 8 required frameworks: `21 CFR Part 11`, `EU Annex 11`, `ALCOA+`, `ICH E6(R3)`, `FDA CSA`, `GDPR`, `HIPAA`, and `SOC 2`.
  - Each framework entry records: `framework_id`, `framework_name`, `controlling_revision`, `applicability` (`Applicable`, `Conditional`, `NotApplicable`), `intended_use_scope`, `jurisdictions`, `accountable_owner`, `approval_status`, `approved_at_utc`, `approved_by`, `review_cadence`, `controls[]` (each with verified `code_evidence[]` and `test_evidence[]`), `deviations[]` (requiring `rationale`, `compensating_control`, and `approved_by`), and `residual_gaps[]`.
  - Conditional frameworks (`GDPR`, `HIPAA`, `SOC 2`) declare the exact deployment and jurisdictional conditions under which they apply alongside their active technical controls (e.g., `KernelIdentityVaultStore` PII isolation, strict tenant isolation, RBAC, and immutable audit trails).
- **Pre-Deployment Gate & CI Enforcement:**
  - `cadence gxp compliance verify [--matrix <path>] [--json]` validates the matrix offline (zero database dependency) and returns exit code `0` only when all 8 frameworks are present, approved, owned, have valid deviation rationales, and reference existing repository evidence paths.
  - `tests/architecture/RegulatoryComplianceMappingTests.cs` enforces the identical invariants on every pull request in `Cadence.Architecture.Tests`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `CORE-AMB-713` and `CORE-NFR-701` (5/5 assertions) with machine-verifiable evidence, preventing unapproved compliance drift prior to regulated deployment.
- **Negative Impact / Technical Debt:** Moving or renaming cited evidence files will fail `RegulatoryComplianceMappingTests` until the matrix is updated in lockstep.
- **Mitigation Strategy:** Run `cadence gxp compliance verify` in preflight/CI and keep control citations anchored to stable kernel, security, database, and qualification test files.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `docs/compliance/`, `packages/cli/`, `tests/architecture/`, `docs/SDLC/05_Security_Compliance_Audit_Spec.md`.
- **Verification Plan:** Execute `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj --filter RegulatoryComplianceMappingTests` and `cadence gxp compliance verify --json` (both valid matrix pass and tampered/broken-path fail-closed negative cases).
