# Cadence Beacon

| Attribute         | Value                                                                         |
| ----------------- | ----------------------------------------------------------------------------- |
| **Tier**          | Tier 1 (Core Clinical Pilot Scope)                                            |
| **Visual Accent** | Emerald (`#059669` / `--accent-beacon`)                                       |
| **Schema**        | `beacon` (PostgreSQL, forced tenant RLS on every table)                       |
| **Staff API**     | `/api/v1/beacon` (hosted in `Cadence.Platform.Host`)                          |
| **Public API**    | `/api/v1/participant` (hosted in physically isolated `Cadence.Beacon.Portal`) |
| **Contracts**     | `products/beacon/Cadence.Products.Beacon.Contracts`                           |
| **Module**        | `products/beacon/Cadence.Products.Beacon`                                     |
| **Public Host**   | `products/beacon/portal/Cadence.Beacon.Portal.csproj`                         |

## Mission & Boundaries

Cadence Beacon owns participant-facing decentralized trial workflows: multilingual electronic informed consent (eConsent), comprehension gating, biometric liveness attestation, versioned amendment re-consent, consent withdrawal, and offline-capable eCOA/ePRO submission replay.

Per **K-TRUTH-1** and **K-SCOPE-1**, Cadence Core owns canonical participant identity, protocol/amendment definitions, and clinical evidence truth. Beacon persists only Beacon workflow state in schema `beacon` using typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`, `ClinicalSiteId`, `ClinicalParticipantId`) and never duplicates canonical entities or joins across schemas.

## Physical Public-Edge Isolation (`Cadence.Beacon.Portal`)

`Cadence.Beacon.Portal` is a physically isolated ASP.NET Core host dedicated to external participant ingress:

- **Zero staff/blinding assembly references:** References ONLY `Cadence.Core.GxP`, `Cadence.Products.Beacon.Contracts`, and `Cadence.Products.Beacon`. It has zero references to `Cadence.Platform.Host`, `Cadence.Products.Allocate*`, `Cadence.Products.Atlas*`, `Cadence.Products.Blueprint*`, `Cadence.Products.Assure*`, `Cadence.Products.Lens*`, `Cadence.Products.Vigil*`, or `Cadence.Workspace.*`.
- **Dedicated participant identity middleware:** Validates participant-scoped credentials independently of staff gateway cookies/tokens. Staff or non-participant tokens are rejected on `/api/v1/participant/*`.
- **Narrow route surface:** Maps ONLY `/healthz/live`, `/healthz/ready`, `/status`, and `/api/v1/participant/*`. Any staff route (`/api/v1/beacon`, `/api/v1/core`, `/api/v1/allocate`, `/api/v1/atlas`) fails closed (`403`/`404`).
- **Blinding protection:** Neither Beacon nor `Cadence.Beacon.Portal` can access `allocate` treatment arm assignments or unblinded randomization tables.

## Core Capabilities

1. **Multilingual eConsent & Template Pinning:** Pins consent templates by `(templateId, revision, locale)` so participants always sign the exact localized version presented.
2. **Comprehension Gate & Recovery:** Enforces minimum comprehension quiz scores prior to signature; failed attempts record audit metadata and allow guided remediation retries without corrupting prior evidence.
3. **Biometric Liveness Attestation:** Verifies single-use, time-bounded liveness attestations bound to participant scope before accepting consent signatures.
4. **21 CFR Part 11 E-Signature Binding:** Binds every consent capture to exact revision hash, verified signer, signing intent, and `IGxPClock` UTC timestamp via `IGxPESignatureService` and Merkle-chained `AuditLogEntry` records.
5. **Amendment Re-Consent Gating:** Tracks protocol amendment re-consent requirements per participant and gates subsequent clinical workflows until required re-consent is executed.
6. **Consent Withdrawal:** Records immutable withdrawal state that preserves all prior signed consent evidence while immediately blocking future participant writes and replayed offline submissions.
7. **Offline eCOA Idempotent Replay & Scope Revalidation:** Deduplicates offline submissions server-side by `IdempotencyKey` (duplicate replays yield one attributable record and return the original confirmation). Every request—including retried offline replays—revalidates participant scope and active eligibility; withdrawn consent or lost eligibility rejects replays with `403`/`409` while preserving historical evidence.
8. **Subject Lifecycle, Encrypted Demographics & `EConsentCompletedConsumer` (Phase 5C-2):** Persists `ClinicalSubject` and `SubjectConsent` in schema `beacon` (`BeaconDbContext`), encrypts demographics via `AesGcmDemographicsEncryptionService` (`DemographicsEncryption__KeyBase64`), routes enrollment disposition through Core `IGxPEnrollmentService` (`1f920117`), exposes `/api/v1/beacon/subjects/*` and `/api/v1/beacon/amendments/reconsent`, and consumes `EConsentCompletedEvent` via MassTransit transactional outbox. Canonical Canvas contract sources (`SubjectStateCodec`, `SubjectTransitionGraph`, `SubjectAuthority`) live under `Subjects/`.

## Legacy Compatibility Bridge

The participant host owns offline eCOA/ePRO submission receipts. A replay must
match the participant's active signed consent revision and the receipt's payload
hash, capture time, and locale. Conflicting retries return `409`. Current
offline replay and consent eligibility use the participant host's process-local
workflow store. Schema-backed receipt persistence is not wired to the host.

- **`apps/econsent/`**: Transitional legacy standalone eConsent service. New eConsent and participant-portal capabilities land in `products/beacon/`; legacy routes remain bridge-compatible during Phase 4 migration.
- **`apps/subject-portal/`**: Participant PWA implementing `OfflineConsentQueuePort` via `src/infrastructure/offline-queue-sync.ts`, encrypting queued payloads at rest, replaying with stable `idempotencyKey` against `/api/v1/participant/offline-submissions`, wiping confirmed entries immediately, and recording metadata-only audit events on denial.
