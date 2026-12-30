# ADR-COMPLIANCE-20261230-asvs-5-0-control-matrix-and-public-edge-hardening: OWASP ASVS 5.0.0 L2/L3 Control Matrix, Declarative Beacon Edge Allowlist, and Fail-Closed Production Transport/Credential Hardening

- **ID:** ADR-COMPLIANCE-20261230-asvs-5-0-control-matrix-and-public-edge-hardening
- **Date:** 2026-12-30
- **Last-Revised:** 2026-12-30
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Core
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2548, ADR-2640, ADR-COMPLIANCE-20261213-core-regulatory-applicability-control-mapping-and-pre-deployment-gate
- **Enforced-By:** tests/architecture/AsvsComplianceMappingTests.cs, packages/cli/src/Commands/GxPComplianceCommands.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconPortalPerimeterTests.cs, tests/Cadence.UnitTests/Security/AsvsCrossChannelQualificationTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `PRD-SYS-190`, `PLAT-NFR-701`, and `CORE-NFR-702`, Cadence Clinical must demonstrate OWASP ASVS 5.0.0 Level 2 and designated Level 3 (Authentication, Sessions, Isolation, Disclosure, and Integrity) compliance across the Foundation Platform, Cadence Core, Gateway, and the public `Cadence.Beacon.Portal` edge. Previously, no machine-verifiable ASVS 5.0.0 control-to-evidence matrix or exclusion register existed, `Cadence.Beacon.Portal` used a broad `/api/v1/participant` prefix check and allowed HMAC participant token fallback in any environment, and `apps/gateway` permitted plain `http://` OIDC token and downstream cluster URLs outside `Development`.

## 2. Decision Drivers & Constraints

- **Machine-Verifiable ASVS 5.0.0 Governance (`PLAT-NFR-701`, `CORE-NFR-702`):** Every applicable ASVS 5.0.0 L2 chapter (V1–V16) and all five designated L3 categories (`Authentication`, `Sessions`, `Isolation`, `Disclosure`, `Integrity`) must map to concrete, verified repository `code_evidence` and `test_evidence` paths, with formal exclusions (`V17` WebRTC, delegated password hashing, and non-executable uploads) recording rationale, compensating control, approver, and next review date.
- **Declarative Public Edge Crossing Allowlist:** `Cadence.Beacon.Portal` must enumerate exact allowed routes and HTTP methods (`BeaconPublicEdgeAllowlist`), retain `403 Forbidden` staff-prefix blocking as defense-in-depth, and fail closed with `404 Not Found` / `405 Method Not Allowed` on undeclared participant subpaths or methods.
- **Fail-Closed Production Credentials & Transport:** Outside `Development` and `Test`, `Cadence.Beacon.Portal` must refuse HMAC participant token fallback and require dedicated OIDC configuration with HTTPS metadata, while `apps/gateway` must refuse plain `http://` for `OIDC_TOKEN_ENDPOINT`, OIDC metadata, and all downstream cluster URLs.
- **Zero Indirect Treatment Disclosure & Blinding Isolation:** Preserve `Cadence.Beacon.Portal`'s DB-free physical isolation, `Allocate`'s `RESTRICTIVE` blinding role barrier (denying all four ordinary product service identities), and prove zero direct or indirect treatment-arm disclosure on participant edge responses.

## 3. Options Considered

### Option 1: Manual ASVS Spreadsheet and Prefix-Based Edge Routing

- **Pros:** Minimal code churn.
- **Cons:** Control mappings drift silently, undeclared participant subpaths pass middleware prefix checks, and cleartext HTTP or dev HMAC secrets can accidentally reach production.

### Option 2: Unified ASVS 5.0.0 Control-Matrix Verifier, Declarative Beacon Allowlist, and Fail-Closed Transport/HMAC Guards (Selected)

- **Pros:** Mirrors the proven `#6571` offline compliance verifier pattern (`cadence gxp compliance verify-asvs` + `AsvsComplianceMappingTests`), enforces fail-closed routing/transport/credential invariants at startup and request time, and closes both `PLAT-NFR-701` (`6/6`) and `CORE-NFR-702` (`7/7`).
- **Cons:** Moving or renaming cited evidence files requires updating `docs/compliance/asvs-control-matrix.json` in the same PR.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Canonical ASVS Matrix & Offline Gate:** `docs/compliance/asvs-control-matrix.json` and `docs/compliance/asvs-control-matrix.schema.json` serve as the authoritative ASVS 5.0.0 L2/L3 control mapping and exclusion register, verified offline via `cadence gxp compliance verify-asvs [--json]` (`CliAsvsMatrixVerifier`) and in CI via `tests/architecture/AsvsComplianceMappingTests.cs`.
- **Beacon Public Edge Hardening:** `products/beacon/portal/BeaconPublicEdgeAllowlist.cs` and `ParticipantPortalMiddleware.cs` enforce exact route-and-method allowlisting while `products/beacon/portal/Program.cs` restricts HMAC participant token validation strictly to `Development` and `Test`.
- **Gateway Transport Hardening:** `apps/gateway/src/Program.cs` requires `https://` for `OIDC_TOKEN_ENDPOINT`, OIDC metadata, and all downstream cluster URLs outside `Development` and `Test`.
- **Cross-Channel Qualification:** `tests/Cadence.UnitTests/Security/AsvsCrossChannelQualificationTests.cs` and `products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconPortalPerimeterTests.cs` verify 1-second revocation freshness, allowed/denied zero-leak cross-channel access, zero indirect treatment disclosure, secret isolation, and workload reachability.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `PLAT-NFR-701` (`6/6`) and `CORE-NFR-702` (`7/7`) with deterministic offline and CI-enforced security compliance evidence.
- **Negative Impact:** Adding new participant BFF endpoints requires registering the route and HTTP method in `BeaconPublicEdgeAllowlist.cs`.

## 6. Implementation & Verification

- **Affected Services / Packages:** `docs/compliance/`, `packages/cli/`, `products/beacon/portal/`, `apps/gateway/`, `tests/architecture/`, `tests/Cadence.UnitTests/Security/`, `products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/`.
- **Verification Plan:** Run `dotnet build Cadence.slnx`, `tests/architecture/Cadence.Architecture.Tests.csproj`, `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`, `cadence gxp compliance verify-asvs --json`, `AsvsCrossChannelQualificationTests`, `BeaconPortalPerimeterTests`, and `--dry-run` parity/ADR governance generators.
