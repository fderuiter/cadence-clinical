# ADR-FRONTEND-20261217-beacon-participant-epro-online-signing-and-clinical-signature-modal: Unified Participant-Edge Direct Online ePRO Signing and Promoted ClinicalSignatureModal Adoption

- **ID:** ADR-FRONTEND-20261217-beacon-participant-epro-online-signing-and-clinical-signature-modal
- **Date:** 2026-12-17
- **Last-Revised:** 2026-12-17
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-FRONTEND-20261209-clinical-signature-modal-part11-attestation-contract
- **Related-ADRs:** None
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconEproParticipantSigningTests.cs, products/beacon/tests/Cadence.Products.Beacon.UnitTests/BeaconEproIngestionServiceTests.cs, apps/subject-portal/tests/epro-online-signing.test.js, packages/ui/tests/clinical_signature_modal.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001` (`BEAC-NFR-703` and `BEAC-NFR-704`), in `apps/subject-portal`, online authenticated ePRO diary submissions previously used a bespoke `SignatureModal.vue` markup with an editable `#sign-username` input, defaulted `requestStepUpSignature` to a staff endpoint unless overridden, and routed online submissions through the offline IndexedDB queue without verifying a single-use `X-Sig-Token` on `POST /api/v1/participant/studies/{studyKey}/epro/submissions`.

To close parity requirements `BEAC-NFR-703` and `BEAC-NFR-704` under 21 CFR Part 11 and the promoted `ClinicalSignatureModal` contract (`ADR-FRONTEND-20261209-clinical-signature-modal-part11-attestation-contract`), the participant portal and Beacon participant edge need a unified direct online ePRO signing contract backed by single-use `X-Sig-Token` verification and shared `ClinicalSignatureModal` adoption.

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 Step-Up Integrity):** Every online participant ePRO submission must obtain a single-use `X-Sig-Token` from `/api/v1/participant/auth/signature-verification` bound to the exact submission path and semantic action `"beacon.epro.submit"`, verified and consumed at the Beacon portal edge and enforced fail-closed at the internal Beacon endpoint, with `verified_sig_token_id` and `signer_display_name` recorded in Merkle audit entries.
- **Driver 2 (Promoted Shared UI & Zero Staff Regressions):** Extend `packages/ui/src/components/clinical/ClinicalSignatureModal.vue` with backward-compatible optional props (`credentialMode`, `allowCustomReason`, `customReasonLabel`, `defaultMeaningCode`, `restoreFocus`) so staff callers remain unaffected while `apps/subject-portal/src/components/SignatureModal.vue` renders a locked `Part11AttestationContext` with zero `#sign-username` and no TOTP input.
- **Driver 3 (Offline PIN Preservation & Credential Hygiene):** Preserve offline PIN-based ePRO signing and `offline-submissions` replay intact, keep `sig_token` strictly in memory (scrubbed in `finally`, never persisted to IndexedDB/localStorage), and fall back cleanly to the encrypted offline queue on transient network failures.

## 3. Options Considered

### Option 1: Keep bespoke `SignatureModal.vue` in `apps/subject-portal`

- **Overview:** Patch the existing portal-local modal markup and wire direct online ePRO signing separately from `packages/ui`.
- **Pros:**
  - Zero changes to `packages/ui/src/components/clinical/ClinicalSignatureModal.vue`.
- **Cons:**
  - Duplicates 21 CFR Part 11 attestation UI, focus management, and credential scrubbing across apps.
  - Violates `BEAC-NFR-704` and the shared `ClinicalSignatureModal` governance standard.

### Option 2: Extend promoted `ClinicalSignatureModal` with optional participant props and unify participant-edge direct online ePRO signing (Selected)

- **Overview:** Add optional, backward-compatible props to `ClinicalSignatureModal.vue`, adopt it in `apps/subject-portal/src/components/SignatureModal.vue`, default `requestStepUpSignature` unconditionally to `/api/v1/participant/auth/signature-verification`, and enforce `X-Sig-Token` verification and Merkle audit linkage across `BeaconPortalBffEndpoints`, `BeaconInternalParticipantEndpoints`, and `BeaconEproIngestionService`.
- **Pros:**
  - Single promoted Part 11 signature modal across staff and participant surfaces with locked signer identity.
  - End-to-end cryptographic `X-Sig-Token` binding and Merkle audit linkage for online ePRO submissions.
  - Preserves offline PIN signing and `offline-submissions` replay without regressions.
- **Cons:**
  - Requires keeping `packages/ui` subpath exports, `components.d.ts`, and `apps/subject-portal` bundle budgets synchronized.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Satisfies `BEAC-NFR-703` and `BEAC-NFR-704` with a single promoted 21 CFR Part 11 signing primitive, strict participant-edge fail-closed verification, and zero regressions to staff signing or offline PIN replay.

## 5. Consequences & Trade-offs

- **Positive Impact:** Unified Part 11 attestation UX with locked participant identity, single-use `X-Sig-Token` protection against replay and cross-endpoint token reuse, and full Merkle audit traceability.
- **Negative Impact / Technical Debt:** Slight increase in lazy-loaded production JS chunks in `apps/subject-portal` (`totalProdJsBytes` cap adjusted from 520 KiB to 545 KiB while keeping all cold-boot budgets well below cap).
- **Mitigation Strategy:** Lazy-load `SignatureModal.vue` and online signing helpers via dynamic `import()` and enforce cold-boot and gzip bundle budgets in CI.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/subject-portal`, `products/beacon/portal` (`Cadence.Beacon.Portal`), `products/beacon/Cadence.Products.Beacon.Contracts`, `products/beacon/Cadence.Products.Beacon`.
- **Verification Plan:** Verified via `BeaconEproParticipantSigningTests`, `BeaconPortalPerimeterTests`, `BeaconEproIngestionServiceTests`, `Cadence.ArchitectureTests`, `packages/ui/tests/clinical_signature_modal.spec.ts`, `apps/subject-portal/tests/epro-online-signing.test.js`, `apps/web/tests/signature_capture.test.js`, `pnpm -r typecheck`, `pnpm frontend:policy`, `pnpm frontend:bundle`, and mobile `390x844` visual verification.
