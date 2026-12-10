# ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching: Clinical Notification Subscription Profiles and Grant-Checked Matching

- **ID:** ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2485, ADR-2664
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Bc06ClinicalNotificationSubscriptionTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-746`, `CORE-FEAT-783`, and `CORE-AMB-715` require governed clinical notification subscriptions that:

1. Remain cleanly separated from commercial billing `Subscription` records.
2. Validate both criteria and delivery channel against an effective deployment profile before activation, keeping disabled channels `Inactive` with zero deliveries.
3. Match only committed, versioned clinical events, deduplicate logical occurrences per `(SubscriptionId, Subject, AggregateVersion)`, and re-evaluate live subscriber grants and blinding visibility before recording eligible deliveries.

## 2. Decision Drivers & Constraints

- **Domain Separation:** Commercial tenant billing (`Subscription`) and clinical/FHIR event notifications (`ClinicalNotificationSubscription`) have distinct lifecycles, authorization models, and RLS isolation requirements.
- **Committed-Only & Deduplicated Matching:** Rolled-back writes or unversioned events must never produce eligible deliveries; redelivery of the same committed aggregate version must be idempotent.
- **Live Grant & Blinding Enforcement:** Subscriber visibility must be re-evaluated at match time via `INodeVisibility` so revoked or blinded subscribers immediately stop receiving deliveries.

## 3. Options Considered

### Option 1: Reuse commercial `Subscription` table or static outbox consumers without profile activation

- **Pros:** Fewer tables in `kernel` schema.
- **Cons:** Conflates commercial billing with clinical event routing, cannot enforce disabled-channel denial, and lacks per-subscriber live grant re-evaluation.

### Option 2: Dedicated `ClinicalNotificationSubscription` aggregate + `ClinicalNotificationMatcher` + `eligible_notification_deliveries` handoff seam (Selected)

- **Pros:** Enforces profile-governed activation (`Webhook` / `InProcess` enabled; `WebSocket` disabled by default), committed-version matching, unique `(tenant_id, deduplication_key)` idempotency, and live `INodeVisibility` checks while providing a clean handoff seam for downstream dispatch (`CORE-FEAT-747`) and resend (`CORE-FEAT-748`).
- **Cons:** Introduces two RLS-isolated tables (`kernel.clinical_notification_subscriptions`, `kernel.eligible_notification_deliveries`).

## 4. Decision Outcome

1. **Profile-Governed Activation (`CORE-FEAT-783`, `CORE-AMB-715`):**
   - `ClinicalNotificationSubscription` starts in `Inactive` status and transitions to `Active` only via `Activate(NotificationChannelProfile, now)`.
   - Disabled channels (`!profile.Enabled`), unsupported resource/event types, or invalid endpoint schemes (e.g., non-HTTPS webhook) fail activation with a structured failure code (`NOTIFICATION.CHANNEL_DISABLED`, `NOTIFICATION.INVALID_ENDPOINT`, etc.), keep the subscription `Inactive`, and produce zero deliveries.
2. **Committed-Change Matching & Live Grant Re-Evaluation (`CORE-FEAT-746`):**
   - `ClinicalNotificationMatcher` is invoked from `InProcessKernelEventPublisher` on committed outbox events only.
   - Events without a versioned `Subject` (`Subject?.Version is null`) are ignored.
   - For every matching active subscription, `INodeVisibility.MaskAsync(tenant, subscriber, [subject])` is evaluated live; any masked/blinded result suppresses delivery.
   - Eligible deliveries are persisted with a unique `(tenant_id, deduplication_key)` per `(SubscriptionId, Subject, AggregateVersion)` so each committed version produces at most one logical delivery.
   - Both new kernel tables enforce PostgreSQL Row-Level Security via `EnableTenantIsolation`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `CORE-FEAT-746`, `CORE-FEAT-783`, and `CORE-AMB-715` under `PRD-SYS-001` with deterministic `IClock` timestamps, strict RLS isolation, and zero leakage to blinded or revoked subscribers.
- **Trade-off:** Downstream transport dispatchers (`CORE-FEAT-747`) and resend workflows (`CORE-FEAT-748`) will consume from `eligible_notification_deliveries` rather than directly from raw outbox rows.

## 6. Implementation & Verification

- **Implementation:** `ClinicalNotificationContracts.cs`, `ClinicalNotificationSubscription.cs`, `ClinicalNotificationMatcher.cs`, `InProcessKernelEventPublisher.cs`, `KernelNotificationStores.cs`, `KernelNotificationSubscriptionEndpoints.cs`, and EF Core migration `20261209215722_AddBc06EvidenceSignaturesAndNotifications` (with PostgreSQL RLS via `EnableTenantIsolation`).
- **Verification:** `tests/Cadence.UnitTests/Kernel/Bc06ClinicalNotificationSubscriptionTests.cs` verifies disabled-channel denial, profile-enforced activation, committed-version deduplication, and live `INodeVisibility` grant/blinding re-evaluation.
