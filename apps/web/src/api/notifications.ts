import {
  QueryClient,
  useMutation,
  useQuery,
} from "@tanstack/vue-query";
import { computed, toValue, type MaybeRefOrGetter } from "vue";
import { isDemoBuild } from "../utils/demoMode";
import { createOpenApiClient, unwrapResponse } from "./client";
import type { KernelPaths, KernelSchemas } from "./kernel/contracts";

const opsClient = createOpenApiClient<KernelPaths>();

export const notificationOpsQueryClient = new QueryClient({
  defaultOptions: {
    queries: { staleTime: 15_000, gcTime: 120_000, retry: false, refetchOnWindowFocus: false },
  },
});

export type OperationalNotificationDelivery =
  KernelSchemas["Kernel_KernelEligibleNotificationDeliveryResponse"];
export type OperationalNotificationDeliveriesPage =
  KernelSchemas["Kernel_KernelOperationalNotificationDeliveriesResponse"];
export type OutboxQuarantineItem =
  KernelSchemas["Kernel_KernelOutboxQuarantineItemResponse"];
export type OutboxQuarantinePage =
  KernelSchemas["Kernel_KernelOutboxQuarantineResponse"];
export type OutboxRequeueResponse =
  KernelSchemas["Kernel_KernelOutboxRequeueResponse"];

export type NotificationDeliveryStatusFilter =
  | ""
  | "Pending"
  | "Claimed"
  | "Delivered"
  | "RetryScheduled"
  | "FailedTerminal";

export type NotificationChannelFilter =
  "" | "Webhook" | "WebSocket" | "InProcess";

export interface OperationalDeliveryQueryParams {
  status?: NotificationDeliveryStatusFilter;
  channelKind?: NotificationChannelFilter;
  eventType?: string;
  limit?: number;
  offset?: number;
}

export interface OutboxQuarantineQueryParams {
  includeRequeued?: boolean;
  streamKey?: string;
  eventType?: string;
  limit?: number;
  offset?: number;
}

export interface RequeueOutboxInput {
  quarantineId: string;
  reason: string;
}

export const notificationOpsKeys = {
  all: ["kernel", "operations", "notifications"] as const,
  deliveries: (params: OperationalDeliveryQueryParams) =>
    [...notificationOpsKeys.all, "deliveries", params] as const,
  quarantine: (params: OutboxQuarantineQueryParams) =>
    ["kernel", "operations", "outbox", "quarantine", params] as const,
};

let demoQuarantineState: OutboxQuarantineItem[] | null = null;

const DEMO_DELIVERIES: OperationalNotificationDelivery[] = [
  ["0194b100-0001-7000-8000-000000000001", "EconsentReconsentRequired", "Webhook", "Site 101 Coordinator", "2026-12-20T14:18:00Z", "site-101-reconsent-v3", "Delivered", 1, null, "2026-12-20T14:18:00Z", null, null],
  ["0194b100-0002-7000-8000-000000000002", "EconsentReconsentRequired", "Webhook", "Central Safety Desk", "2026-12-20T14:18:00Z", "safety-desk-reconsent-v3", "RetryScheduled", 2, "2026-12-20T14:26:00Z", null, null, "HTTP 503 Upstream timeout"],
  ["0194b100-0003-7000-8000-000000000003", "ProtocolAmendmentPublished", "Webhook", "Lab A Integration", "2026-12-20T14:05:00Z", "lab-a-amendment-v2", "FailedTerminal", 5, null, null, "2026-12-20T14:05:00Z", "Max retries exhausted: TLS handshake failed"],
  ["0194b100-0004-7000-8000-000000000004", "QueryOpened", "InProcess", "Lead Data Manager", "2026-12-20T13:52:00Z", "ldm-query-opened-v1", "Delivered", 1, null, "2026-12-20T13:52:00Z", null, null],
].map(([delivery_id, event_type, channel_kind, endpoint, eligible_at, deduplication_key, status, attempts, next_attempt_at, delivered_at, failed_at, last_error]) => ({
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
}));

function getDemoQuarantineItems(): OutboxQuarantineItem[] {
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

export async function listOperationalNotificationDeliveries(
  params: OperationalDeliveryQueryParams = {}
): Promise<OperationalNotificationDeliveriesPage> {
  if (isDemoBuild()) {
    const filtered = DEMO_DELIVERIES.filter(
      (i) =>
        (!params.status || i.status === params.status) &&
        (!params.channelKind || i.channel_kind === params.channelKind) &&
        (!params.eventType || i.event_type === params.eventType)
    );
    return {
      correlation_id: "demo-deliveries",
      items: filtered,
      total_count: filtered.length,
      limit: params.limit ?? 50,
      offset: params.offset ?? 0,
    };
  }
  return unwrapResponse(
    opsClient.GET("/api/v1/kernel/operations/notifications/deliveries", {
      params: {
        query: {
          status: params.status || undefined,
          channelKind: params.channelKind || undefined,
          eventType: params.eventType || undefined,
          limit: params.limit ?? 50,
          offset: params.offset ?? 0,
        },
      },
    })
  );
}

export async function listQuarantinedOutboxMessages(
  params: OutboxQuarantineQueryParams = {}
): Promise<OutboxQuarantinePage> {
  if (isDemoBuild()) {
    const filtered = getDemoQuarantineItems().filter(
      (i) =>
        (params.includeRequeued || !i.requeued_at) &&
        (!params.streamKey || i.stream_key === params.streamKey) &&
        (!params.eventType || i.event_type === params.eventType)
    );
    return {
      correlation_id: "demo-quarantine",
      items: filtered,
      total_count: filtered.length,
      limit: params.limit ?? 50,
      offset: params.offset ?? 0,
    };
  }
  return unwrapResponse(
    opsClient.GET("/api/v1/kernel/operations/outbox/quarantine", {
      params: {
        query: {
          includeRequeued: params.includeRequeued ?? false,
          streamKey: params.streamKey || undefined,
          eventType: params.eventType || undefined,
          limit: params.limit ?? 50,
          offset: params.offset ?? 0,
        },
      },
    })
  );
}

export async function requeueQuarantinedOutboxMessage(
  input: RequeueOutboxInput
): Promise<OutboxRequeueResponse> {
  if (isDemoBuild()) {
    const match = getDemoQuarantineItems().find(
      (i) => i.quarantine_id === input.quarantineId
    );
    if (!match || match.requeued_at) {
      const err = new Error(
        "The quarantined outbox event has already been requeued."
      ) as Error & { status?: number };
      err.status = 409;
      throw err;
    }
    match.requeued_at = new Date().toISOString();
    match.requeued_by = "ops.admin";
    match.requeue_reason = input.reason.trim();
    return { correlation_id: "demo-requeue", item: { ...match } };
  }
  return unwrapResponse(
    opsClient.POST(
      "/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
      {
        params: { path: { quarantineId: input.quarantineId } },
        body: { reason: input.reason.trim() },
      }
    )
  );
}

export function useOperationalNotificationDeliveriesQuery(
  params: MaybeRefOrGetter<OperationalDeliveryQueryParams>,
  queryClient: QueryClient = notificationOpsQueryClient
) {
  return useQuery<OperationalNotificationDeliveriesPage>(
    {
      queryKey: computed(() => notificationOpsKeys.deliveries(toValue(params))),
      queryFn: () => listOperationalNotificationDeliveries(toValue(params)),
      retry: false,
    },
    queryClient
  );
}

export function useQuarantinedOutboxQuery(
  params: MaybeRefOrGetter<OutboxQuarantineQueryParams>,
  queryClient: QueryClient = notificationOpsQueryClient
) {
  return useQuery<OutboxQuarantinePage>(
    {
      queryKey: computed(() => notificationOpsKeys.quarantine(toValue(params))),
      queryFn: () => listQuarantinedOutboxMessages(toValue(params)),
      retry: false,
    },
    queryClient
  );
}

export function useRequeueQuarantinedOutboxMutation(
  queryClient: QueryClient = notificationOpsQueryClient
) {
  return useMutation<OutboxRequeueResponse, Error, RequeueOutboxInput>(
    {
      mutationFn: requeueQuarantinedOutboxMessage,
      onSuccess: async () => {
        await queryClient.invalidateQueries({
          queryKey: ["kernel", "operations", "outbox", "quarantine"],
        });
      },
    },
    queryClient
  );
}

export const notificationsService = {
  listOperationalDeliveries: listOperationalNotificationDeliveries,
  listQuarantinedOutbox: listQuarantinedOutboxMessages,
  requeueQuarantinedOutbox: requeueQuarantinedOutboxMessage,
  getNotifications: (options: OperationalDeliveryQueryParams = {}) =>
    listOperationalNotificationDeliveries(options).then((page) => page.items),
};
