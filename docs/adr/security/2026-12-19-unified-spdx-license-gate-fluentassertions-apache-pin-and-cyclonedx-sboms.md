# ADR-SECURITY-20261219-unified-spdx-license-gate-fluentassertions-apache-pin-and-cyclonedx-sboms: Unified SPDX License Gate, Apache-2.0 FluentAssertions 7.x Pin, and Attested CycloneDX Release SBOMs

- **ID:** ADR-SECURITY-20261219-unified-spdx-license-gate-fluentassertions-apache-pin-and-cyclonedx-sboms
- **Date:** 2026-12-19
- **Last-Revised:** 2027-01-02
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2524, ADR-COMPLIANCE-20261213-core-regulatory-applicability-control-mapping-and-pre-deployment-gate
- **Enforced-By:** packages/tooling_core/src/Services/LicenseComplianceService.cs, packages/tooling_core/src/Services/DotNetRestoreGraphReader.cs, packages/tooling_core/src/Services/DotNetSbomGeneratorService.cs, packages/tooling_core/src/Services/DependencyValidatorService.DotNetPackages.cs, packages/cli/src/Commands/GxPSbomCommands.cs, packages/cli/src/Services/Gates/ContractsAndFrontendGates.cs, scripts/verify-release-envelope.mjs, .github/workflows/ci.yml, .github/workflows/qualify-release-candidate.yml, .github/workflows/production-pipeline.yml, tests/Cadence.UnitTests/Packages/LicenseComplianceServiceTests.cs, tests/Cadence.UnitTests/Packages/DotNetSbomGeneratorServiceTests.cs, tests/Cadence.UnitTests/Runtime/ProductionReleaseEnvelopeWorkflowTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-053

---

## 1. Context & Problem Statement

Cadence Clinical is a proprietary commercial GxP clinical research platform, yet it previously lacked automated SPDX license allowlist/denylist enforcement across its resolved .NET (NuGet) and frontend (pnpm) dependency graphs and emitted no CycloneDX SBOMs in its qualification or production release pipelines. Because license governance relied solely on a hardcoded `MassTransit` 8.x check, commercially licensed `FluentAssertions` `8.11.0` entered `Directory.Packages.props` across all test projects, and GxP release bundles (`tmp_etmf/`) shipped without machine-verifiable Software of Unknown Provenance (SOUP) inventories required under FDA CSA, EU Annex 11, and SOC 2.

## 2. Decision Drivers & Constraints

- **Immediate commercial-license remediation:** Eliminate active commercial-license exposure from `FluentAssertions 8.x` without churning hundreds of test files during active parallel feature PRs.
- **Native AOT & zero-reflection CLI constraint:** `Cadence.Cli` publishes as Native AOT (`linux-x64`); license scanning must use source-generated `System.Text.Json` and local restored artifacts (`obj/project.assets.json` + `.nuspec` and `pnpm-lock.yaml` + `node_modules/**/package.json`) with zero runtime reflection or third-party SaaS dependencies.
- **Fail-closed GxP governance:** Missing license metadata, disallowed copyleft/commercial licenses, expired exemptions, or `build-time-only`/`test-only` packages leaking into runtime assets must fail both local `cadence check` and CI.
- **Cryptographically attested SOUP/SBOM provenance:** Qualification and production pipelines must generate, verify, archive, and attest CycloneDX 1.6 JSON SBOMs using SHA-pinned GitHub Actions (`aquasecurity/trivy-action`, `actions/attest-sbom`) with least-privilege permissions.

## 3. Options Considered

### Option 1: Rely on Manual Reviews and Ad-Hoc Major-Version Pin Checks

- **Overview:** Add a single `FluentAssertions` version check without an SPDX policy ledger, unified CLI gate, or CycloneDX SBOMs.
- **Pros:**
  - Minimal initial code footprint.
- **Cons:**
  - Does not detect transitive copyleft/commercial licenses in NuGet or pnpm.
  - Leaves FDA CSA / EU Annex 11 / SOC 2 SOUP/SBOM requirements unaddressed.

### Option 2: Unified Native AOT SPDX License Gate, Apache-2.0 FluentAssertions 7.2.0 Pin, and Attested CycloneDX 1.6 SBOMs (Selected)

- **Overview:** Introduce `docs/SDLC/license_policy.json`, implement `LicenseComplianceService` in `Cadence.ToolingCore`, register `licenses` and `frontend-dependencies` in `QualityGates.All`, pin `FluentAssertions` to Apache-2.0 `7.2.0` with a `< 8.0.0` guard and Dependabot ignore rule, and emit/verify/attest CycloneDX 1.6 SBOMs in release workflows.
- **Pros:**
  - Enforces compound SPDX expressions (`AND`, `OR`, `WITH`, parentheses) across 100% of direct and transitive NuGet and pnpm dependencies locally and in CI.
  - Eliminates `FluentAssertions 8.x` commercial exposure immediately with zero test-file merge conflicts, while documenting a clean follow-up migration path to `AwesomeAssertions`.
  - Produces audit-ready, cryptographically attested CycloneDX 1.6 SBOMs in `tmp_etmf/` and GHCR registries.
- **Cons:**
  - Requires keeping `docs/SDLC/license_policy.json` exemptions current prior to `review_due_utc` expiration.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **SPDX License Policy Ledger:** `docs/SDLC/license_policy.json` defines the explicit permissive SPDX `allowlist`, prohibited `denylist` (`GPL-*`, `AGPL-*`, `SSPL-*`, `BUSL-*`, `Proprietary`, `Commercial`), and schema-validated, time-bounded `exemptions` (`build-time-only` for `SonarAnalyzer.CSharp` with `PrivateAssets="all"`, `test-only` for `NetArchTest.Rules`).
- **FluentAssertions 7.2.0 Pin & Future Path:** `Directory.Packages.props` pins `FluentAssertions` at `7.2.0` (final Apache-2.0 release), `DependencyValidatorService.DotNetPackages.cs` rejects `>= 8.0.0`, and `.github/dependabot.yml` ignores `>= 8.0.0`. A dedicated follow-up PR will migrate test assertions to `AwesomeAssertions` (Apache-2.0) once in-flight feature PRs land.
- **CycloneDX 1.6 Release SBOMs:** `qualify-release-candidate.yml` generates and attests CycloneDX 1.6 JSON SBOMs for every qualified GHCR container image via SHA-pinned `aquasecurity/trivy-action` and `actions/attest-sbom`; `production-pipeline.yml` runs `cadence check licenses`, generates the deterministic `.NET` source SBOM (`tmp_etmf/sbom-source-dotnet.cdx.json`) via the Native AOT `cadence gxp sbom --ecosystem dotnet` command directly from restored `obj/project.assets.json` graphs and `.nuspec` metadata (sharing `DotNetRestoreGraphReader` with `LicenseComplianceService`), generates the `pnpm` source SBOM (`tmp_etmf/sbom-source-pnpm.cdx.json`) via SHA-pinned `aquasecurity/trivy-action` scoped to `pnpm-lock.yaml`, enforces fail-closed CycloneDX 1.6 completeness and ecosystem-purity verification via `scripts/verify-release-envelope.mjs --verify-sboms`, verifies image SBOM attestations (`--predicate-type https://cyclonedx.org/bom`), attests both source SBOMs against `RELEASE_ENVELOPE_MANIFEST.json`, and archives all SBOMs and the license report in `tmp_etmf/` and `RELEASE_ENVELOPE_MANIFEST.json`. <!-- deid-ignore: CycloneDX predicate URI, not PHI -->

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates commercial-license exposure immediately, closes transitive license blind spots across both ecosystems, integrates `frontend-dependencies` into `cadence check`, and closes FDA CSA / EU Annex 11 / SOC 2 SOUP/SBOM traceability gaps.
- **Negative Impact / Technical Debt:** `FluentAssertions 7.2.0` is an LTS/frozen Apache-2.0 line until the `AwesomeAssertions` migration PR executes; CI `security` job installs `node_modules` via `setup-node-pnpm` (cached) to verify pnpm `package.json` license metadata.
- **Mitigation Strategy:** Track `review_due_utc` dates in `docs/SDLC/license_policy.json` (enforced fail-closed by `LicenseComplianceService`), enforce `FluentAssertions < 8.0.0` in `DependencyValidatorService`, and schedule the standalone `AwesomeAssertions` migration PR.

## 6. Implementation & Verification

- **Affected:** `docs/SDLC/license_policy.json`, `Directory.Packages.props`, `.github/dependabot.yml`, `packages/tooling_core/src/Services/LicenseComplianceService*.cs`, `packages/tooling_core/src/Services/DotNetRestoreGraphReader.cs`, `packages/tooling_core/src/Services/DotNetSbomGeneratorService.cs`, `packages/tooling_core/src/Services/DependencyValidatorService.DotNetPackages.cs`, `packages/tooling_core/src/Services/FrontendQualityGateService.cs`, `packages/cli/src/Commands/GxPSbomCommands.cs`, `packages/cli/src/Services/Gates/ContractsAndFrontendGates.cs`, `packages/cli/src/Services/ci-local-overrides.json`, `scripts/verify-release-envelope.mjs`, `.github/workflows/{ci,qualify-release-candidate,production-pipeline}.yml`, `docs/compliance/regulatory-applicability-matrix.json`, and CLI/tooling unit tests.
- **Verification:** Verified via `node scripts/run-cli.js check licenses`, `node scripts/run-cli.js gxp sbom --ecosystem dotnet`, `node scripts/verify-release-envelope.mjs --self-test`, `node scripts/run-cli.js check frontend-dependencies`, `node scripts/run-cli.js check workflow-security`, `node scripts/run-cli.js check adrs`, `DotNetSbomGeneratorServiceTests`, `LicenseComplianceServiceTests`, `QualityGateRegistryTests`, `LocalCiPlanTests`, `ProductionReleaseEnvelopeWorkflowTests`, and `RegulatoryComplianceMappingTests`.
