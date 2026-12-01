# ADR-TOOLING-20261201-port-secret-scans-to-c-and-slim-toolchains: Port secret scans to C# and slim toolchains

- **ID:** ADR-TOOLING-20261201-port-secret-scans-to-c-and-slim-toolchains
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** tests/Cadence.UnitTests/Packages/SecretScannerTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-004

---

## 1. Context & Problem Statement

Following the Native AOT migration of repository quality gates to `Cadence.Cli` and `Cadence.ToolingCore`, workstation setup and CI pipelines still carried residual Python, third-party GitHub Action, and container build-tool dependencies across four areas:

1. **Dual-Scanner Secret Gate & Python Virtualenv Friction:** `DetectSecretsGateService` shelled out to a Python `.cadence/venv` `detect-secrets==1.5.0` installation provisioned by `cadence doctor`, while `SecretScanner` in `packages/tooling_core/src/Security/SecretScanner.cs` lacked high-entropy string, JWT, Basic Auth, and generic secret-keyword detectors, skipped `tests/` and `fixtures/` directories, and did not evaluate `baselines/secrets/<unit>.secrets.baseline.json` SHA-1 hashes. In CI, `QualityGates.cs` aliased `detect-secrets` to `SecurityAuditorService`, causing `.github/workflows/ci.yml` (`secrets` job) to execute the same C# scan twice alongside an unused PyPI `pip install detect-secrets==1.5.0` step, and forcing `docker/Dockerfile.dotnet` to install `python3` and `python3-venv`.
2. **Duplicate `pnpm` Action Bootstrap:** Eight workflow steps across `.github/workflows/ci.yml` (6), `deploy-docs.yml` (1), and `production-pipeline.yml` (1) still invoked third-party `pnpm/action-setup` instead of activating the `packageManager` pin in `package.json` through Node.js Corepack (`ADR-2508`).
3. **Unverified Ad-Hoc CI Linter Downloads & Script Actions:** `.github/workflows/ci.yml` (`workflow-lint`) mixed external `rhysd/actionlint`, an inline `curl` download of `hadolint` without SHA-256 verification, and an unpinned `sudo apt-get install -y shellcheck`, even though `DoctorProvisioningService` and `CliLinterGateService` already verified SHA-256 checksums for pinned `actionlint`, `hadolint`, and `shellcheck` binaries under `.cadence/bin`. Separately, `.github/workflows/sanitize-bot-comment.yml` loaded the Node.js `actions/github-script` runtime solely to run two regex replacements and a single GitHub REST `PATCH`.
4. **SCE Container Toolchain & Package Bloat:** `docker/sce/python/Dockerfile` retained `build-essential` (`gcc`/`g++`), `pip`, `setuptools`, and unqualified transitive packages (`urllib3`, `msgpack`) in the final runtime layer, and `docker/sce/r/Dockerfile` retained `-dev` header packages (`libcurl4-openssl-dev`, `libssl-dev`, `libxml2-dev`) unnecessary for pre-compiled Posit Package Manager binaries.

## 2. Decision Drivers & Constraints

- **Zero Workstation Python Dependency (`PRD-SYS-001`):** `cadence doctor`, pre-commit hooks, and `cadence check` must run end-to-end on workstations and `.NET` SDK containers with no `python`, `python3`, or `uv` binary on `PATH`.
- **Fail-Closed Secret & Baseline Parity (`PRD-SYS-004`):** The native C# `SecretScanner` must detect high-entropy hex (`3.0`) and base64 (`4.5`) strings, JSON Web Tokens, Basic Auth URI credentials, and secret keyword assignments, apply Yelp `detect-secrets` v1.5.0 false-positive heuristics from `baselines/secrets/config.json`, scan `tests/` and `fixtures/`, and verify SHA-1 hashes against `baselines/secrets/*.secrets.baseline.json` shards (32 baselined findings across 13 files) while rejecting stale baseline entries.
- **Supply-Chain Minimization & CI Parity (`PRD-SYS-004`):** Workflow steps must activate `pnpm` via Corepack, provision CLI linters through checksum-verified `doctor --auto-fix --linters-only`, keep `CiPlan.cs` synchronized with `.github/workflows/ci.yml`, and preserve all SLSA provenance attestations, Trivy scans, and SARIF uploads.
- **GxP Statistical Compute Hardening (`PRD-SYS-001`, `PRD-SYS-004`):** SCE Python and R runtime images must exclude compilers, `-dev` headers, `pip`, `setuptools`, and unqualified packages while keeping all 8 pre-installed Python scientific packages (`pandas==3.1.1`, `numpy==2.5.5`, `scipy==1.18.1`, `polars==2.1.0`, `scikit-learn==1.9.1`, `statsmodels==0.15.0`, `matplotlib==3.11.2`, `seaborn==0.13.2`), `LockfileValidatorService` allowlists, non-root `sce` (`10001`) execution, and read-only network-isolated runtime rules intact.

## 3. Options Considered

### Option 1: Port Secret Detection & Baseline Verification to C# and Slim CI and SCE Toolchains (Selected)

- **Overview:** Extend `SecretScanner` (`SecretScanner.cs` and `SecretScanner.Heuristics.cs`) and `SecretsBaselineCleanerService` (`SecretsBaselineCleanerService.cs` and `SecretsBaselineCleanerService.Verification.cs`) in `Cadence.ToolingCore` to own all regex, entropy, heuristic, inline `pragma: allowlist secret`, and sharded SHA-1 baseline checks; delete `DetectSecretsGateService` and `.cadence/venv` provisioning; switch CI workflows to Corepack, `doctor --auto-fix --linters-only`, and `gh api` + `sed -E`; and convert `docker/sce/python/Dockerfile` to a multi-stage build while stripping `-dev` headers from `docker/sce/r/Dockerfile` and Python from `docker/Dockerfile.dotnet`.
- **Pros:**
  - Eliminates Python from developer workstation setup, pre-commit hooks, CI secret scanning, and `docker/Dockerfile.dotnet` while closing the `tests/` and `fixtures/` secret-scanning gap.
  - Enforces deterministic SHA-256 verification for `actionlint`, `hadolint`, and `shellcheck` identically in local `cadence doctor` and CI `workflow-lint`.
  - Removes 10 third-party GitHub Action / unpinned installer invocations across `.github/workflows/` and strips compilers, package managers, and `-dev` headers from GxP SCE runtime containers.
- **Cons:**
  - Heuristic filters in `SecretScanner.Heuristics.cs` must be maintained in C# alongside `baselines/secrets/config.json`.

### Option 2: Retain Python `detect-secrets`, Third-Party Setup Actions, and Single-Stage SCE Builds

- **Overview:** Keep `.cadence/venv` Python provisioning for `detect-secrets`, leave `pnpm/action-setup`, `rhysd/actionlint`, `actions/github-script`, and inline `curl`/`apt-get` linter installs in GitHub Actions, and keep single-stage SCE Dockerfiles.
- **Pros:**
  - Requires no C# heuristic port or workflow refactoring.
- **Cons:**
  - Preserves workstation Python setup failures, duplicated CI scan steps, unverified linter binary downloads, and compiler/package-manager attack surface inside regulated SCE images.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Consolidating secret detection, heuristic filtering, and sharded SHA-1 baseline verification in Native AOT-safe C# eliminates the last workstation Python requirement while increasing coverage across `tests/` and `fixtures/`. Pairing that port with Corepack activation, checksum-verified CLI linter provisioning, `gh api` comment sanitization, and compiler-free SCE runtime images reduces supply-chain and container attack surfaces without altering clinical runtime contracts or qualified scientific package versions.

## 5. Consequences & Trade-offs

- **Positive Impact:** Single-binary C# secret scanning and baseline drift detection (`check security`, `check clean-secrets`), zero Python dependency on workstations and `.NET` SDK containers, SHA-256-verified CI linters, Corepack-managed `pnpm` across all workflows, and hardened SCE Python and R runtime images.
- **Negative Impact / Technical Debt:** Future adjustments to secret false-positive heuristics require C# unit-tested updates in `SecretScanner.Heuristics.cs` rather than Python plugin configuration.
- **Mitigation Strategy:** Comprehensive unit tests in `SecretScannerTests`, `QualityGateRegistryTests`, `LocalCiPlanTests`, `DoctorCommandTests`, `PreCommitGuardrailsTests`, and `ContainerImagePinTests` lock detector parity, baseline shard verification, CI plan alignment, and SCE Dockerfile invariants.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/tooling_core`, `packages/cli`, `baselines/secrets/config.json`, `.github/workflows/`, `docker/Dockerfile.dotnet`, `docker/sce/python/Dockerfile`, `docker/sce/r/Dockerfile`, `tests/Cadence.UnitTests`, `docs/`.
- **Verification Plan:** Publish `Cadence.Cli` with Native AOT (`TreatWarningsAsErrors`), run `Cadence.ArchitectureTests` and `Cadence.UnitTests`, verify `cadence doctor` and `cadence check` under a Python-free `PATH`, run `scripts/test_installer_checksums.sh`, validate SCE container builds and runtime package imports, and pass `pnpm cadence check`.
