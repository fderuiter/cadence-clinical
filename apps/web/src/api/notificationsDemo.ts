import type { KernelSchemas } from "./kernel/contracts";

type OperationalNotificationDelivery =
  KernelSchemas["Kernel_KernelEligibleNotificationDeliveryResponse"];
type OutboxQuarantineItem =
  KernelSchemas["Kernel_KernelOutboxQuarantineItemResponse"];

let demoQuarantineState: OutboxQuarantineItem[] | null = null;

export const DEMO_DELIVERIES: OperationalNotificationDelivery[] = [
  [
    "0194b100-0001-7000-8000-000000000001",
    "EconsentReconsentRequired",
    "Webhook",
    "Site 101 Coordinator",
    "2026-12-20T14:18:00Z",
    "site-101-reconsent-v3",
    "Delivered",
    1,
    null,
    "2026-12-20T14:18:00Z",
    null,
    null,
  ],
  [
    "0194b100-0002-7000-8000-000000000002",
    "EconsentReconsentRequired",
    "Webhook",
    "Central Safety Desk",
    "2026-12-20T14:18:00Z",
    "safety-desk-reconsent-v3",
    "RetryScheduled",
    2,
    "2026-12-20T14:26:00Z",
    null,
    null,
    "HTTP 503 Upstream timeout",
  ],
  [
    "0194b100-0003-7000-8000-000000000003",
    "ProtocolAmendmentPublished",
    "Webhook",
    "Lab A Integration",
    "2026-12-20T14:05:00Z",
    "lab-a-amendment-v2",
    "FailedTerminal",
    5,
    null,
    null,
    "2026-12-20T14:05:00Z",
    "Max retries exhausted: TLS handshake failed",
  ],
  [
    "0194b100-0004-7000-8000-000000000004",
    "QueryOpened",
    "InProcess",
    "Lead Data Manager",
    "2026-12-20T13:52:00Z",
    "ldm-query-opened-v1",
    "Delivered",
    1,
    null,
    "2026-12-20T13:52:00Z",
    null,
    null,
  ],
].map(
  ([
    delivery_id,
    event_type,
    channel_kind,
    endpoint,
    eligible_at,
    deduplication_key,
    status,
    attempts,
    next_attempt_at,
    delivered_at,
    failed_at,
    last_error,
  ]) => ({
    subscription_id: "0194b000-0001-7000-8000-000000000001",
    event_id: "0194b010-0001-7000-8000-000000000001",
    subject_ref: "enrollment:CADENCE-101-SITE-101",
    aggregate_version: 3,
    max_attempts: 5,
    delivery_id: delivery_id as string,
    event_type: event_type as string,
    channel_kind: channel_kind as string,
    endpoint: endpoint as string,
    eligible_at: eligible_at as string,
    deduplication_key: deduplication_key as string,
    status: status as string,
    attempts: attempts as number,
    next_attempt_at: next_attempt_at as string | null,
    delivered_at: delivered_at as string | null,
    failed_at: failed_at as string | null,
    last_error: last_error as string | null,
  })
);

export function getDemoQuarantineItems(): OutboxQuarantineItem[] {
  if (!demoQuarantineState) {
    demoQuarantineState = [
      {
        quarantine_id: "0194b200-0001-7000-8000-000000000001",
        outbox_message_id: "0194b210-0001-7000-8000-000000000001",
        event_id: "0194b220-0001-7000-8000-000000000001",
        stream_key: "study:CADENCE-101:site:SITE-101",
        event_type: "EconsentReconsentRequired",
        attempts: 5,
        reason: "MaxAttemptsExceeded",
        last_error: "Downstream notification relay timed out after 5 attempts",
        enqueued_at: "2026-12-20T13:40:00Z",
        quarantined_at: "2026-12-20T14:12:00Z",
        requeued_at: null,
        requeued_by: null,
        requeue_reason: null,
      },
      {
        quarantine_id: "0194b200-0002-7000-8000-000000000002",
        outbox_message_id: "0194b210-0002-7000-8000-000000000002",
        event_id: "0194b220-0002-7000-8000-000000000002",
        stream_key: "study:CADENCE-101:lab:LAB-A",
        event_type: "ProtocolAmendmentPublished",
        attempts: 5,
        reason: "MaxAttemptsExceeded",
        last_error: "TLS handshake failed on Lab A webhook relay",
        enqueued_at: "2026-12-20T13:15:00Z",
        quarantined_at: "2026-12-20T14:05:00Z",
        requeued_at: null,
        requeued_by: null,
        requeue_reason: null,
      },
    ];
  }
  return demoQuarantineState;
}
