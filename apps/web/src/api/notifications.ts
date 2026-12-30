import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import { computed, toValue, type MaybeRefOrGetter } from "vue";
import { isDemoBuild } from "../utils/demoMode";
import { createOpenApiClient, unwrapResponse } from "./client";
import type { KernelPaths, KernelSchemas } from "./kernel/contracts";
import { DEMO_DELIVERIES, getDemoQuarantineItems } from "./notificationsDemo";

const opsClient = createOpenApiClient<KernelPaths>();

export const notificationOpsQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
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
