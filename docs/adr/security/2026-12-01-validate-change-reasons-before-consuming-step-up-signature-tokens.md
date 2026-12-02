# ADR-SECURITY-20261201-validate-change-reasons-before-consuming-step-up-signature-tokens: Validate change reasons before consuming step-up signature tokens

- **ID:** ADR-SECURITY-20261201-validate-change-reasons-before-consuming-step-up-signature-tokens
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** security
- **Scope:** Core, Workspace, Blueprint, Folio, Assure, Allocate
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2495, ADR-2515
- **Enforced-By:** packages/security/src/Authentication/SigTokenVerifier.cs, packages/security/src/Authentication/ElectronicSignatureEndpointFilter.cs, tests/Cadence.UnitTests/Packages/SignatureTokenTests.cs, tests/Cadence.UnitTests/Kernel/Api/KernelProtocolGovernanceEndpointsTests.cs, apps/web/tests/signature_capture.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under 21 CFR 11.200(a)(1) (`SRS-SYS-005`) and `PRD-CRF-010`, electronic-signature endpoints require both a single-use 60-second step-up token (`X-Sig-Token`, issued by `/api/v1/auth/signature-verification` behind a 5-requests-per-minute rate limit) and, on mutating clinical/governance routes, a reason-for-change (`X-Change-Reason`) of at least 10 trimmed characters.

Previously, `ElectronicSignatureEndpointFilter` invoked `SigTokenVerifier.VerifyAndConsumeAsync`, which recorded the token's `jti` in `ISigTokenUseStore` (`consumed_signature_tokens`) before downstream `X-Change-Reason` validation ran in `KernelCommandPipeline` (`422 K.Command.ReasonForChangeRequired`) or Execution's `ChangeReasonHeaderFilter` (`400 Bad Request`). Whenever a request arrived with a valid `X-Sig-Token` and a missing or `< 10` character `X-Change-Reason`, the endpoint rejected the write as intended, but the caller's step-up token had already been durably consumed, forcing repeated re-authentication against the 5-per-minute rate limit.

At the same time, missing, expired, or unbound `X-Sig-Token` headers must continue to fail closed with `401 REAUTHENTICATION_REQUIRED` even when `X-Change-Reason` is absent, and signed `GET` export routes or standalone endpoints without a 10-character reason contract must not have one imposed on them.

## 2. Decision Drivers & Constraints

- **Single-use step-up integrity (`SRS-SYS-005`, ADR-2515):** A valid `X-Sig-Token` must sign at most one completed mutation, and missing/invalid/unbound tokens must always return `401 REAUTHENTICATION_REQUIRED` first.
- **Change-reason auditability (`PRD-CRF-010`, ADR-2495):** `X-Change-Reason` must be decoded exclusively through `ChangeReasonHeader` and `SignedChangeReason` (`IKernelChangeReason`), returning `422 K.Command.ReasonForChangeRequired` on Kernel routes and `400 Bad Request` on Execution routes when shorter than 10 trimmed characters.
- **Rate-limit preservation:** Preserve the 5-per-minute rate limit on `/api/v1/auth/signature-verification` without burning unspent tokens on recoverable reason-length errors.
- **Static catalog & Native AOT compatibility:** Keep `.RequireElectronicSignature(...)` call-site syntax compatible with `CodeMetadataCatalog.SignedEndpoints` and keep `Cadence.Security` free of reflection for Native AOT CLI builds.

## 3. Options Considered

### Option 1: Split `SigTokenVerifier` into `ValidateBound` + `ConsumeAsync` with `ISignaturePreConsumeCheck` endpoint metadata (Selected)

- **Overview:** Promote non-consuming `SigTokenVerifier.ValidateBound` and durable `SigTokenVerifier.ConsumeAsync` to public methods (`VerifyAndConsumeAsync` delegates to both in order). In `ElectronicSignatureEndpointFilter`, run `ValidateBound` first (returning `401 REAUTHENTICATION_REQUIRED` on any failure), evaluate ordered `ISignaturePreConsumeCheck` endpoint metadata second (returning `422` on signed Kernel routes via `KernelErrorEndpoints.ValidateSignedChangeReason` or `400` on Execution routes via `ChangeReasonRequired`), and call `ConsumeAsync` only after pre-consume checks succeed.
- **Pros:**
  - Guarantees `401 REAUTHENTICATION_REQUIRED` takes precedence when `X-Sig-Token` is missing, expired, or unbound, even if `X-Change-Reason` is absent.
  - Preserves unspent `jti` values when `X-Change-Reason` fails length/encoding checks, allowing the caller to correct the reason and retry once with the same valid token.
  - Leaves signed `GET` exports and standalone services without a 10-character contract untouched, and keeps `.RequireElectronicSignature(...)` syntax compatible with `CodeMetadataCatalog.SignedEndpoints`.
- **Cons:**
  - Introduces an explicit `ISignaturePreConsumeCheck` metadata interface in `Cadence.Security.Authentication`.

### Option 2: Reorder `.RequireChangeReasonHeader()` ahead of `.RequireElectronicSignature(...)`

- **Overview:** Register reason validation filters ahead of `ElectronicSignatureEndpointFilter` in the Minimal API pipeline.
- **Pros:**
  - Requires no changes to `SigTokenVerifier`.
- **Cons:**
  - Violates the step-up contract (`SRS-SYS-005`): requests missing both `X-Sig-Token` and `X-Change-Reason` would return `400`/`422` instead of `401 REAUTHENTICATION_REQUIRED`, breaking step-up re-authentication prompts and failing to cover Kernel routes where reason validation lived inside `KernelCommandPipeline`.

### Option 3: Roll back `consumed_signature_tokens` rows on downstream 4xx responses

- **Overview:** Consume `jti` up front and delete the `consumed_signature_tokens` record if the downstream filter or handler returns `400` or `422`.
- **Pros:**
  - Keeps `ElectronicSignatureEndpointFilter` unaware of pre-consume checks.
- **Cons:**
  - Weakens append-only replay-cache guarantees under concurrency and risks reopening a replay window if another error occurs after partial side effects.

## 4. Decision Outcome

- **Chosen Option:** Option 1 (`ValidateBound` -> `ISignaturePreConsumeCheck` -> `ConsumeAsync`).
- **Justification:** Satisfies both `SRS-SYS-005` (`401 REAUTHENTICATION_REQUIRED` precedence and single-use consumption) and `PRD-CRF-010` (10-character `X-Change-Reason` enforcement via `ChangeReasonHeader` and `SignedChangeReason`) without un-consuming replay records or altering signed-endpoint AST discovery.

## 5. Consequences & Trade-offs

- **Positive Impact:** Recoverable `X-Change-Reason` validation failures (`400` on Execution randomization routes, `422 K.Command.ReasonForChangeRequired` on signed Kernel routes) no longer burn rate-limited step-up tokens, and frontend `SignatureCaptureModal` separates canonical `AttestationMeaning` (`#sig-meaning`) from `X-Change-Reason` (`#sig-change-reason`) with client-side 10-character validation prior to credential clearing or token issuance.
- **Negative Impact / Technical Debt:** Endpoints that require pre-consume validation opt in via `ISignaturePreConsumeCheck` metadata (`ChangeReasonRequired` or `AddSignaturePreConsumeCheck`).
- **Mitigation Strategy:** Shared helpers (`ChangeReasonEndpointExtensions.RequireChangeReasonHeader` and `KernelErrorEndpoints.ValidateSignedChangeReason`) centralize the check, backed by xUnit and Vitest regression suites.

## 6. Implementation & Verification

- **Affected Packages / Services:** `packages/security`, `packages/kernel/src/Cadence.Kernel.Modules`, `packages/kernel/src/Cadence.Kernel.Application`, `packages/kernel/src/Cadence.Kernel.Api`, `apps/execution/module`, `apps/execution/src`, and `apps/web`.
- **Verification Plan:** Verified via `SignatureTokenTests`, `KernelProtocolGovernanceEndpointsTests`, `Cadence.ArchitectureTests`, and `apps/web` Vitest suites.
