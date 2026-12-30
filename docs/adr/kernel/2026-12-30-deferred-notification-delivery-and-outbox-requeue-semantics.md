# ADR-KERNEL-20261230-deferred-notification-delivery-and-outbox-requeue-semantics: Deferred Notification Per-Recipient Delivery Semantics and Authorized Outbox Requeue

- **ID:** ADR-KERNEL-20261230-deferred-notification-delivery-and-outbox-requeue-semantics
- **Date:** 2026-12-30
- **Last-Revised:** 2026-12-30
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Workspace
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2334, ADR-2449, ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelDeferredNotificationsAndOutboxRequeuePostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`WORK-FEAT-776` (Track deferred delivery per recipient), `WORK-FEAT-777` (Requeue a failed deferred event), and `WORK-AMB-719` require settling how Cadence Kernel tracks deferred notification delivery outcomes per recipient, isolates partial recipient failures, and authorizes manual requeue of quarantined outbox events:

1. **Acceptance vs. Recipient Completion:** Staging an `eligible_notification_deliveries` row after outbox matching establishes eligibility, not downstream receipt. Operators and owners must distinguish `Pending`, `Claimed`, `Delivered`, `RetryScheduled`, and `FailedTerminal` outcomes per recipient.
2. **Partial Failure Isolation:** When a single committed clinical event matches multiple subscriptions/recipients, failure or retry of one recipient must never block, roll back, or suppress delivery to independent recipients.
3. **Authorized Outbox Requeue & Competing Claims:** Quarantined outbox messages (`kernel.outbox_quarantine_messages`) must only be requeued by authorized platform operators (`core.operations.manage` + platform operator role) within the caller's PostgreSQL RLS tenant boundary, with an explicit audit reason, single-transaction atomicity, and `409 Conflict` protection against duplicate or competing requeues.

## 2. Decision Drivers & Constraints

- **GxP Data Integrity (`PRD-SYS-001`, `PRD-CDR-006`):** All state transitions, retry schedules, lease expirations, and requeue timestamps must derive deterministically from `IClock` (never `DateTime.UtcNow`), and every persisted error summary must be sanitized via `KernelTelemetryDiagnostics.SanitizeErrorSummary` to prevent PHI/secret leakage.
- **At-Least-Once Semantics Without Downstream Exactly-Once Claims:** External webhook/channel endpoints may receive a retried or requeued event after a prior attempt timed out or partially succeeded; downstream consumers must remain idempotent using the per-recipient `deduplication_key` (`(SubscriptionId, Subject, AggregateVersion)`).
- **Strict Tenant Isolation & Blinding:** Forced PostgreSQL Row-Level Security (`EnableTenantIsolation`) applies to both `kernel.eligible_notification_deliveries` and `kernel.outbox_quarantine_messages`. Owner views (`GET /notifications/subscriptions/{subscriptionId}/eligible-deliveries`) remain strictly owner-scoped, while operational consoles require `core.operations.manage` and platform operator role.

## 3. Options Considered

### Option 1: Kernel-Native Per-Recipient Delivery State Machine + Authorized Outbox Requeue API (Selected)

- **Pros:** Reuses `kernel.eligible_notification_deliveries` and `kernel.outbox_quarantine_messages` under forced PostgreSQL RLS, uses `FOR UPDATE SKIP LOCKED` for lease-safe concurrent claiming and single-transaction requeue, preserves independent per-recipient outcome tracking, and surfaces live operational telemetry in Cadence Workspace via generated Kernel OpenAPI contracts.
- **Cons:** Adds delivery lifecycle columns to `kernel.eligible_notification_deliveries` and requeue audit columns (`requeued_at`, `requeued_by`, `requeue_reason`) with a filtered active-quarantine unique index (`WHERE requeued_at IS NULL`) to `kernel.outbox_quarantine_messages`.

### Option 2: External Notification Queue / Separate Microservice

- **Pros:** Offloads retry loops outside the Kernel host.
- **Cons:** Violates the 2+8 architecture boundary by introducing a third runtime/datastore, weakens transactional coupling with the Kernel outbox, and duplicates RLS and audit-trail enforcement.

## 4. Decision Outcome

1. **Per-Recipient Delivery Lifecycle (`WORK-FEAT-776`, `WORK-AMB-719`):**
   - `eligible_notification_deliveries` tracks `status` (`Pending`, `Claimed`, `Delivered`, `RetryScheduled`, `FailedTerminal`), `attempts`, `max_attempts`, `next_attempt_at`, `claimed_by`, `claimed_until`, `delivered_at`, `failed_at`, and sanitized `last_error`.
   - `KernelNotificationDispatcher` (driven by leader-locked `KernelNotificationDispatchService` under lease key `"notification-dispatch"`) claims due rows (`Pending` or `RetryScheduled` where `next_attempt_at <= now`, or expired `Claimed` leases) using `FOR UPDATE SKIP LOCKED`.
   - Each claimed recipient row is dispatched independently via `INotificationChannelDispatcher`. A successful dispatch records `Delivered` and `delivered_at`. A transient failure increments `attempts`, sanitizes the error, and either schedules exponential backoff (`RetryScheduled` with `next_attempt_at = now + 2^(attempts-1) * baseBackoff`) or transitions to `FailedTerminal` with `failed_at` once `attempts >= max_attempts`.
   - Partial delivery recovery is isolated per recipient: a recipient that already transitioned to `Delivered` is never re-dispatched when another recipient retries or fails terminally.
2. **Authorized Outbox Quarantine Requeue (`WORK-FEAT-777`, `WORK-AMB-719`):**
   - `IOutboxQuarantineService.RequeueAsync` executes inside a single database transaction using `FOR UPDATE SKIP LOCKED` on both the quarantine row and its backing `outbox_messages` row.
   - If the quarantine row does not exist within the caller's tenant RLS scope, the API returns `404 Not Found`. If already requeued (`requeued_at IS NOT NULL`) or concurrently locked/requeued by a competing operator, it returns `409 Conflict`.
   - On success, `outbox_quarantine_messages` records `requeued_at`, `requeued_by`, and trimmed `requeue_reason`, while `outbox_messages` resets `quarantined_at = NULL`, `attempts = 0`, `next_attempt_at = now`, `last_error = NULL`, `claimed_by = NULL`, and `claimed_until = NULL`, unblocking the stream for the next relay pass.
   - A filtered unique index `WHERE requeued_at IS NULL` on `(tenant_id, outbox_message_id)` allows a requeued message that fails again to be quarantined cleanly without colliding with historical requeue records.
   - Explicit replay semantics: requeuing restores at-least-once relay eligibility on the outbox stream without claiming downstream exactly-once delivery; downstream subscribers rely on `deduplication_key` idempotency.
3. **Operational & Owner Surfaces:**
   - Operational endpoints (`GET /api/v1/kernel/operations/notifications/deliveries`, `GET /api/v1/kernel/operations/outbox/quarantine`, `POST /api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue`) require `core.operations.manage` and platform operator authorization.
   - Owner endpoint (`GET /notifications/subscriptions/{subscriptionId}/eligible-deliveries`) remains strictly owner-only and returns per-recipient delivery outcome fields.

## 5. Consequences & Trade-offs

- **Positive Impact:** Resolves `WORK-AMB-719` and closes `WORK-FEAT-776` and `WORK-FEAT-777` with real PostgreSQL RLS, `FOR UPDATE SKIP LOCKED` concurrency safety, sanitized telemetry, and a live Workspace operational console backed by synced Kernel OpenAPI types.
- **Trade-off:** External webhook consumers must honor `deduplication_key` idempotency under at-least-once retry and manual outbox requeue semantics.

## 6. Implementation & Verification

- **Implementation:** `ClinicalNotificationContracts.cs`, `NotificationDispatchContracts.cs`, `KernelNotificationStores.cs`, `KernelNotificationDispatcher.cs`, `KernelBackgroundJobs.cs`, `KernelOutboxQuarantineService.cs`, `KernelNotificationAndOutboxOperationsEndpoints.cs`, `KernelNotificationSubscriptionEndpoints.cs`, EF Core migration `20261230110517_AddDeferredNotificationDispatchAndOutboxRequeue`, and Workspace operational console (`apps/web/src/api/notifications.ts`, `apps/web/src/views/NotificationsView.vue`).
- **Verification:** `tests/Cadence.IntegrationTests/Kernel/KernelDeferredNotificationsAndOutboxRequeuePostgresTests.cs` verifies independent per-recipient delivery/retry/terminal failure, unauthorized `403` denial, cross-tenant RLS `404` isolation, atomic outbox requeue with stream unblocking, and `409 Conflict` duplicate requeue rejection against live PostgreSQL 18.
