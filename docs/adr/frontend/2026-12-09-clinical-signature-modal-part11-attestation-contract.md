# ADR-FRONTEND-20261209-clinical-signature-modal-part11-attestation-contract: Compile-Time-Enforced ClinicalSignatureModal and Part 11 Attestation Contract

- **ID:** ADR-FRONTEND-20261209-clinical-signature-modal-part11-attestation-contract
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2449, ADR-2515, ADR-2653, ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** packages/ui/tests/clinical_signature_modal.spec.ts, packages/ui/tests/signing.test.js, apps/web/tests/signature_capture.test.js, apps/web/tests/session_logout_signature_primitives.spec.ts
- **Authors:** @cadence-frontend
- **Deciders:** @cadence-frontend

---

## 1. Context & Problem Statement

Per `DESIGN.md`, `PRD-SYS-001`, and P0 requirement `WORK-NFR-710` (tracked under `WORK-AMB-705`), every regulated 21 CFR Part 11 §11.50 electronic signature flow in Cadence Workspace and Beacon must display the exact target record, exact approved revision, authenticated signer identity, verified role, signing meaning, and dual UTC + site-local timestamp before accepting step-up credentials.

Prior to this decision:

1. **Unstructured signing modal props:** `apps/web/src/features/signatures/components/SignatureCaptureModal.vue` lived only inside `apps/web` and accepted loose, optional string props (`username`, `signerName`, `signerRole`, `reasons`). Callers could omit record title, exact revision, or verified role without a compile-time error.
2. **Editable signer identity & role drift:** Signer name and role could remain editable even when the authenticated OIDC session already established the signer's identity and verified role, weakening 21 CFR Part 11 §11.50 attribution clarity.
3. **Ad-hoc unavailable-signing states:** Callers had no uniform first-class gate inside the signature primitive to block credential capture when a record revision became stale, an identity provider was degraded, or the user lacked signing authority.
4. **Raw meaning codes & UUID leakage:** Signing reasons were frequently passed as raw screaming-snake codes (`APPROVAL`, `CLINICAL_QC`), and record labels risked exposing raw UUIDs instead of human-readable clinical titles and short revision digests.

## 2. Decision Drivers & Constraints

- **21 CFR Part 11 §11.50 & §11.200 Compliance:** Electronic signature manifestations must clearly present signer printed name, date and time of execution (UTC + site IANA timezone), and human-readable meaning of signing bound to the exact record revision, and must wipe step-up credentials (`password`, `totp`) immediately on submit, cancel, Escape, or error.
- **Compile-Time Enforcement:** `ClinicalSignatureModal` in `packages/ui` must require a structured `attestation: Part11AttestationContext` prop so new TypeScript callers cannot omit record title, exact revision, authenticated signer, verified role, or signing meaning options.
- **Zero Raw Identifiers & Design System Alignment:** Zero raw UUIDs/GUIDs in attestation copy, zero inline hex colors, `tabular-nums` for versions and timestamps, `>= 48px` touch targets on `<= 1024px`, and WCAG 2.1 AA compliance (`axe-core` zero violations).
- **Non-Breaking Workspace Migration:** Existing `SignatureCaptureModal.vue` consumers and legacy unit tests must remain backwards-compatible during incremental adoption while all 12 Workspace signing callers migrate to structured `Part11AttestationContext`.

## 3. Options Considered

### Option 1: Keep `SignatureCaptureModal.vue` Local to `apps/web` and Add Optional Banner Props

- **Overview:** Add optional `recordTitle` and `recordVersion` props to `apps/web`'s local modal without promoting a shared primitive to `packages/ui`.
- **Pros:**
  - ✅ Minimal diff in `packages/ui`.
- **Cons:**
  - ❌ Callers can still omit record and revision context silently.
  - ❌ Beacon (`apps/subject-portal`) cannot share the governed Part 11 attestation surface.

### Option 2 (Chosen): Shared `ClinicalSignatureModal` Primitive in `packages/ui` with Required `Part11AttestationContext`

- **Overview:** Promote `ClinicalSignatureModal.vue` to `packages/ui/src/components/clinical/` backed by `ClinicalModal`, requiring `attestation: Part11AttestationContext` with read-only OIDC-verified signer/role attribution, dual UTC + site-local timestamps, human-readable meaning labels, immediate credential clearing, and a first-class `availability: { canSign: false, reason, actionLabel? }` gate. Refactor `apps/web`'s `SignatureCaptureModal.vue` into a thin backwards-compatible adapter and migrate all 12 Workspace signing callers via `buildWorkspaceAttestation`.
- **Pros:**
  - ✅ Compile-time enforcement of Part 11 attestation context across Workspace and Beacon.
  - ✅ Single governed layout matching `DESIGN.md` with read-only OIDC identity lock and unavailable-signing gate.
  - ✅ Preserves `defineLazyOverlay` chunk splitting and backwards compatibility for legacy tests.
- **Cons:**
  - ⚠️ Requires maintaining a thin deprecation-warning adapter in `apps/web` until all legacy unit tests pass structured `attestation` directly.

## 4. Decision Outcome

1. **Promote `ClinicalSignatureModal` to `packages/ui`:** Export `ClinicalSignatureModal`, `Part11AttestationContext`, `Part11SigningMeaning`, `Part11SigningAvailability`, `ClinicalSignatureSubmitPayload`, `DEFAULT_PART11_SIGNING_MEANINGS`, `formatSigningMeaningLabel`, `normalizeSigningMeanings`, and `formatAttestationTimestamp` from `packages/ui` (`packages/ui/src/index.js`, `packages/ui/index.js`, `packages/ui/index.d.ts`, `packages/ui/signing.js`).
2. **Enforce Read-Only Attestation & Unavailable-Signing Gate:**
   - Top `ATTESTATION RECORD` band displays Target Record, Exact Revision (`tabular-nums`), locked Authenticated Signer, OIDC-verified Role, and dual UTC + site-local timestamp.
   - When `attestation.availability?.canSign === false`, suppress credential inputs and the `Verify & Sign` button, rendering an accessible `role="alert"` notice and optional recovery CTA (`@unavailable-action`).
   - Clear `password` and `totp` immediately on submit (after cloning the payload), cancel, Escape, modal close, or error prop updates.
3. **Thin Workspace Adapter & Caller Migration:**
   - Refactor `apps/web/src/features/signatures/components/SignatureCaptureModal.vue` to wrap `ClinicalSignatureModal`, delegating `verifySignature` / `signDocument` / `onSign` and emitting a one-time deprecation warning when mounted without `attestation`.
   - Provide `apps/web/src/features/signatures/attestation.ts` (`buildWorkspaceAttestation`, `sanitizeAttestationLabel`, `formatShortRevisionLabel`) and migrate all 12 Workspace signing callers (`ProposalApproveForm`, `ProtocolVersionsSection`, `ValidationSection`, `useSignedKernelLock` [`LocksSection`, `ScopeLockControls`], `EcrfSignaturesSection`, `SimulationGovernanceActions`, `ParticipantStateChange`, `RtsmSupplySection`, `CrcFormRenderer`, `ICFBuilderView`, `AuditView`) to pass structured `Part11AttestationContext`.

## 5. Consequences & Trade-offs

- **Positive:** Every Workspace signing flow now presents a uniform, 21 CFR Part 11 §11.50-compliant attestation record bound to the exact target record and revision before step-up credentials are entered, with zero raw UUIDs or inline hex styles.
- **Negative / Follow-Up:** Backend statutory-scope retention, historical export, and tamper-evidence verification under `WORK-AMB-705` remain tracked separately on the backend/kernel side; this ADR closes the frontend attestation, role-binding, and unavailable-signing contract portion of `WORK-AMB-705` and advances `WORK-NFR-710`.

## 6. Implementation & Verification

- Enforced by `packages/ui/tests/clinical_signature_modal.spec.ts`, `packages/ui/tests/signing.test.js`, `apps/web/tests/signature_capture.test.js`, and `apps/web/tests/session_logout_signature_primitives.spec.ts`.
