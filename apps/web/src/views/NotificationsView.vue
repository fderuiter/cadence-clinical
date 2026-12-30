<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalTimestamp } from "ui/clinical";
import {
  ClinicalDrawer,
  ClinicalIcon,
  ClinicalTabs,
  type ClinicalTabItem,
} from "ui/components";
import {
  useOperationalNotificationDeliveriesQuery,
  useQuarantinedOutboxQuery,
  useRequeueQuarantinedOutboxMutation,
  type NotificationChannelFilter,
  type NotificationDeliveryStatusFilter,
  type OutboxQuarantineItem,
} from "../api/notifications";

const activeTab = ref<"deliveries" | "quarantine">("deliveries");
const statusFilter = ref<NotificationDeliveryStatusFilter>("");
const channelFilter = ref<NotificationChannelFilter>("");
const searchFilter = ref("");
const quarantineSearch = ref("");

const selectedQuarantine = ref<OutboxQuarantineItem | null>(null);
const requeueReason = ref("");
const requeueError = ref<string | null>(null);
const requeueErrorStatus = ref<number | null>(null);
const requeueSuccessMessage = ref<string | null>(null);

const deliveryQueryParams = computed(() => ({
  status: statusFilter.value,
  channelKind: channelFilter.value,
  limit: 100,
  offset: 0,
}));

const deliveriesQuery =
  useOperationalNotificationDeliveriesQuery(deliveryQueryParams);
const quarantineQuery = useQuarantinedOutboxQuery(() => ({
  includeRequeued: false,
  limit: 100,
  offset: 0,
}));
const requeueMutation = useRequeueQuarantinedOutboxMutation();

const quarantinedItems = computed(
  () => quarantineQuery.data.value?.items ?? []
);
const quarantinedCount = computed(() =>
  Number(quarantineQuery.data.value?.total_count ?? 0)
);

const tabs = computed<ClinicalTabItem[]>(() => [
  { id: "deliveries", label: "Recipient Deliveries" },
  {
    id: "quarantine",
    label:
      quarantinedCount.value > 0
        ? `Quarantined Outbox (${quarantinedCount.value})`
        : "Quarantined Outbox",
  },
]);

const filteredDeliveries = computed(() => {
  const items = deliveriesQuery.data.value?.items ?? [];
  const term = searchFilter.value.trim().toLowerCase();
  if (!term) return items;
  return items.filter(
    (item) =>
      formatEventLabel(item.event_type).toLowerCase().includes(term) ||
      item.event_type.toLowerCase().includes(term) ||
      formatRecipientLabel(item.endpoint).toLowerCase().includes(term)
  );
});

const filteredQuarantine = computed(() => {
  const term = quarantineSearch.value.trim().toLowerCase();
  if (!term) return quarantinedItems.value;
  return quarantinedItems.value.filter(
    (item) =>
      formatEventLabel(item.event_type).toLowerCase().includes(term) ||
      formatStreamLabel(item.stream_key).toLowerCase().includes(term) ||
      item.reason.toLowerCase().includes(term)
  );
});

function extractStatus(err: unknown): number | null {
  if (!err || typeof err !== "object") return null;
  const candidate = err as { status?: unknown; statusCode?: unknown };
  if (typeof candidate.status === "number") return candidate.status;
  if (typeof candidate.statusCode === "number") return candidate.statusCode;
  return null;
}

const deliveriesErrorStatus = computed(() =>
  extractStatus(deliveriesQuery.error.value)
);
const quarantineErrorStatus = computed(() =>
  extractStatus(quarantineQuery.error.value)
);

function formatEventLabel(eventType: string): string {
  const known: Record<string, string> = {
    EconsentReconsentRequired: "eConsent Re-consent Required",
    ProtocolAmendmentPublished: "Protocol Amendment Published",
    QueryOpened: "Query Opened (Folio eCRF)",
  };
  if (known[eventType]) return known[eventType];
  return eventType.replace(/([a-z])([A-Z])/g, "$1 $2");
}

function formatChannelLabel(channelKind: string): string {
  if (channelKind === "InProcess") return "In-Process";
  return channelKind;
}

function formatOutcomeLabel(status: string): string {
  const labels: Record<string, string> = {
    Delivered: "Delivered",
    RetryScheduled: "Retry Scheduled",
    FailedTerminal: "Failed",
    Pending: "Pending",
    Claimed: "In Progress",
  };
  return labels[status] ?? status;
}

function outcomeClass(status: string): string {
  if (status === "Delivered") return "outcome-delivered";
  if (status === "RetryScheduled") return "outcome-retry";
  if (status === "FailedTerminal") return "outcome-failed";
  return "outcome-pending";
}

function formatRecipientLabel(endpoint: string): string {
  if (!endpoint.startsWith("http")) return endpoint;
  try {
    const parsed = new URL(endpoint);
    return parsed.hostname;
  } catch {
    return endpoint;
  }
}

function formatStreamLabel(streamKey: string): string {
  return streamKey.replace(/:/g, " / ");
}

function formatQuarantineReason(reason: string): string {
  const labels: Record<string, string> = {
    MaxAttemptsExceeded: "Max Attempts Exceeded",
    PoisonConsumerError: "Consumer Rejection",
    MalformedEnvelope: "Malformed Event Envelope",
  };
  return labels[reason] ?? reason;
}

function resetDeliveryFilters(): void {
  statusFilter.value = "";
  channelFilter.value = "";
  searchFilter.value = "";
}

function openRequeueDrawer(item: OutboxQuarantineItem): void {
  selectedQuarantine.value = item;
  requeueReason.value = "";
  requeueError.value = null;
  requeueErrorStatus.value = null;
  requeueSuccessMessage.value = null;
}

function closeRequeueDrawer(): void {
  selectedQuarantine.value = null;
  requeueReason.value = "";
  requeueError.value = null;
  requeueErrorStatus.value = null;
}

async function submitRequeue(): Promise<void> {
  if (!selectedQuarantine.value) return;
  const trimmed = requeueReason.value.trim();
  if (!trimmed) {
    requeueError.value = "An audit reason for change is required.";
    return;
  }
  requeueError.value = null;
  requeueErrorStatus.value = null;
  try {
    await requeueMutation.mutateAsync({
      quarantineId: selectedQuarantine.value.quarantine_id,
      reason: trimmed,
    });
    requeueSuccessMessage.value = `Requeued ${formatEventLabel(selectedQuarantine.value.event_type)} for relay processing.`;
    closeRequeueDrawer();
  } catch (err: unknown) {
    const status = extractStatus(err);
    requeueErrorStatus.value = status;
    if (status === 403) {
      requeueError.value =
        "Access denied (403 Forbidden): platform operator authority is required to requeue quarantined events.";
    } else if (status === 409) {
      requeueError.value =
        "Requeue conflict (409 Conflict): this event was already requeued or claimed concurrently.";
    } else {
      requeueError.value =
        err instanceof Error ? err.message : "Failed to requeue event.";
    }
  }
}
</script>

<template>
  <div id="section-notifications" class="ops-page">
    <header class="ops-header">
      <h1>Deferred Notifications &amp; Outbox Operations</h1>
      <p>
        Per-recipient clinical delivery outcomes and authorized outbox
        quarantine recovery.
      </p>
    </header>

    <ClinicalTabs
      v-model="activeTab"
      :tabs="tabs"
      variant="underline"
      aria-label="Outbox Views"
    />

    <div
      v-if="activeTab === 'deliveries' && quarantinedCount > 0"
      class="quarantine-alert-strip"
      role="status"
    >
      <p>
        {{ quarantinedCount }} quarantined outbox
        {{ quarantinedCount === 1 ? "event is" : "events are" }} holding back
        aggregate streams.
      </p>
      <button
        id="btn-review-quarantined"
        type="button"
        class="ops-btn"
        @click="activeTab = 'quarantine'"
      >
        Review Quarantined Outbox
      </button>
    </div>

    <div
      v-if="requeueSuccessMessage"
      class="ops-banner ops-banner-success"
      role="status"
    >
      {{ requeueSuccessMessage }}
    </div>

    <!-- Recipient Deliveries Tab -->
    <section
      v-if="activeTab === 'deliveries'"
      class="ops-panel"
      aria-label="Recipient Deliveries"
    >
      <div class="ops-toolbar">
        <label class="sr-only" for="filter-status">Status</label>
        <select id="filter-status" v-model="statusFilter" class="ops-select">
          <option value="">All Statuses</option>
          <option value="Delivered">Delivered</option>
          <option value="RetryScheduled">Retry Scheduled</option>
          <option value="FailedTerminal">Failed</option>
          <option value="Pending">Pending</option>
        </select>

        <label class="sr-only" for="filter-channel">Channel</label>
        <select id="filter-channel" v-model="channelFilter" class="ops-select">
          <option value="">All Channels</option>
          <option value="Webhook">Webhook</option>
          <option value="InProcess">In-Process</option>
          <option value="WebSocket">WebSocket</option>
        </select>

        <label class="sr-only" for="filter-search"
          >Filter by event or recipient</label
        >
        <input
          id="filter-search"
          v-model="searchFilter"
          type="text"
          class="ops-input"
          placeholder="Filter by event or recipient..."
        />

        <button
          id="btn-reset-filters"
          type="button"
          class="ops-btn"
          @click="resetDeliveryFilters"
        >
          Reset Filters
        </button>
      </div>

      <div v-if="deliveriesQuery.isPending.value" class="ops-state">
        Loading delivery outcomes...
      </div>
      <div
        v-else-if="deliveriesErrorStatus === 403"
        id="notifications-error-403"
        class="ops-state ops-state-error"
        role="alert"
      >
        <ClinicalIcon name="x-circle" :size="16" />
        <span>
          Access Denied (403 Forbidden): platform operator authority is required
          to view operational notification deliveries.
        </span>
      </div>
      <div
        v-else-if="deliveriesQuery.isError.value"
        class="ops-state ops-state-error"
        role="alert"
      >
        <ClinicalIcon name="alert-triangle" :size="16" />
        <span>{{
          deliveriesQuery.error.value?.message || "Failed to load deliveries."
        }}</span>
      </div>
      <div v-else-if="filteredDeliveries.length === 0" class="ops-state">
        No recipient deliveries match the active filters.
      </div>
      <div v-else class="ops-table-wrap">
        <table id="recipient-deliveries-table" class="ops-table">
          <thead>
            <tr>
              <th scope="col">Event</th>
              <th scope="col">Recipient</th>
              <th scope="col">Channel</th>
              <th scope="col">Outcome</th>
              <th scope="col" class="num-col">Attempts</th>
              <th scope="col">Next Retry / Last Attempt</th>
              <th scope="col">Last Error</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredDeliveries" :key="row.delivery_id">
              <td class="primary-cell">
                {{ formatEventLabel(row.event_type) }}
              </td>
              <td>{{ formatRecipientLabel(row.endpoint) }}</td>
              <td>{{ formatChannelLabel(row.channel_kind) }}</td>
              <td>
                <span :class="['outcome-text', outcomeClass(row.status)]">
                  {{ formatOutcomeLabel(row.status) }}
                </span>
              </td>
              <td class="num-col tabular-nums">
                {{ row.attempts }} / {{ row.max_attempts }}
              </td>
              <td class="tabular-nums">
                <ClinicalTimestamp
                  :value="
                    row.next_attempt_at ||
                    row.delivered_at ||
                    row.failed_at ||
                    row.eligible_at
                  "
                  :label="row.status === 'RetryScheduled' ? 'Retry' : undefined"
                />
              </td>
              <td class="error-cell">{{ row.last_error || "—" }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- Quarantined Outbox Tab -->
    <section v-else class="ops-panel" aria-label="Quarantined Outbox">
      <div class="ops-toolbar">
        <label class="sr-only" for="filter-quarantine"
          >Filter quarantined streams</label
        >
        <input
          id="filter-quarantine"
          v-model="quarantineSearch"
          type="text"
          class="ops-input"
          placeholder="Filter by stream, event, or reason..."
        />
      </div>

      <div v-if="quarantineQuery.isPending.value" class="ops-state">
        Loading quarantined outbox streams...
      </div>
      <div
        v-else-if="quarantineErrorStatus === 403"
        id="quarantine-error-403"
        class="ops-state ops-state-error"
        role="alert"
      >
        <ClinicalIcon name="x-circle" :size="16" />
        <span>
          Access Denied (403 Forbidden): platform operator authority is required
          to inspect quarantined outbox streams.
        </span>
      </div>
      <div
        v-else-if="quarantineQuery.isError.value"
        class="ops-state ops-state-error"
        role="alert"
      >
        <ClinicalIcon name="alert-triangle" :size="16" />
        <span>{{
          quarantineQuery.error.value?.message ||
          "Failed to load quarantined outbox."
        }}</span>
      </div>
      <div v-else-if="filteredQuarantine.length === 0" class="ops-state">
        No quarantined outbox events are currently holding back aggregate
        streams.
      </div>
      <div v-else class="ops-table-wrap">
        <table id="quarantined-outbox-table" class="ops-table">
          <thead>
            <tr>
              <th scope="col">Aggregate Stream</th>
              <th scope="col">Event</th>
              <th scope="col" class="num-col">Attempts</th>
              <th scope="col">Quarantine Reason</th>
              <th scope="col">Quarantined At</th>
              <th scope="col">Action</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in filteredQuarantine" :key="item.quarantine_id">
              <td class="primary-cell">
                {{ formatStreamLabel(item.stream_key) }}
              </td>
              <td>{{ formatEventLabel(item.event_type) }}</td>
              <td class="num-col tabular-nums">{{ item.attempts }}</td>
              <td>{{ formatQuarantineReason(item.reason) }}</td>
              <td class="tabular-nums">
                <ClinicalTimestamp :value="item.quarantined_at" />
              </td>
              <td>
                <button
                  type="button"
                  class="ops-btn ops-btn-primary"
                  @click="openRequeueDrawer(item)"
                >
                  Requeue
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <ClinicalDrawer
      :open="selectedQuarantine !== null"
      title="Requeue Quarantined Event"
      subtitle="Atomically returns this event to pending and unblocks its aggregate stream."
      size="md"
      :restore-focus="true"
      @close="closeRequeueDrawer"
    >
      <div v-if="selectedQuarantine" class="drawer-body">
        <dl class="drawer-summary">
          <div>
            <dt>Event</dt>
            <dd>{{ formatEventLabel(selectedQuarantine.event_type) }}</dd>
          </div>
          <div>
            <dt>Aggregate Stream</dt>
            <dd>{{ formatStreamLabel(selectedQuarantine.stream_key) }}</dd>
          </div>
          <div>
            <dt>Last Error</dt>
            <dd>{{ selectedQuarantine.last_error || "—" }}</dd>
          </div>
        </dl>

        <div
          v-if="requeueError"
          class="ops-banner ops-banner-error"
          role="alert"
        >
          {{ requeueError }}
        </div>

        <label class="drawer-label" for="requeue-reason-input">
          Reason for change (required for audit trail)
        </label>
        <textarea
          id="requeue-reason-input"
          v-model="requeueReason"
          rows="3"
          class="ops-textarea"
          placeholder="Describe why the downstream issue is resolved and safe to replay..."
        />
      </div>

      <template #footer="{ close }">
        <div class="drawer-footer">
          <button type="button" class="ops-btn" @click="close">Cancel</button>
          <button
            id="btn-confirm-requeue"
            type="button"
            class="ops-btn ops-btn-primary"
            :disabled="requeueMutation.isPending.value || !requeueReason.trim()"
            @click="submitRequeue"
          >
            {{
              requeueMutation.isPending.value
                ? "Requeuing..."
                : "Confirm Requeue"
            }}
          </button>
        </div>
      </template>
    </ClinicalDrawer>
  </div>
</template>

<style scoped>
.ops-page { max-width: 1280px; margin: 0 auto; padding: 24px; }
.ops-header { margin-bottom: 16px; }
.ops-header h1 { font-size: 1.25rem; font-weight: 700; color: var(--semantic-color-text-primary, #0f172a); margin: 0 0 4px; }
.ops-header p, .ops-state { font-size: 0.8125rem; color: var(--semantic-color-text-secondary, #475569); margin: 0; }
.quarantine-alert-strip { display: flex; align-items: center; justify-content: space-between; gap: 16px; margin: 16px 0; padding: 10px 16px; background: var(--semantic-color-surface-card, #fff); border: 1px solid var(--semantic-color-border-subtle, #e2e8f0); border-left: 4px solid #d97706; border-radius: 6px; font-size: 0.8125rem; }
.quarantine-alert-strip p { margin: 0; font-weight: 500; color: var(--semantic-color-text-primary, #0f172a); }
.ops-panel { margin-top: 16px; background: var(--semantic-color-surface-card, #fff); border: 1px solid var(--semantic-color-border-subtle, #e2e8f0); border-radius: 8px; overflow: hidden; }
.ops-toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; padding: 12px 16px; border-bottom: 1px solid var(--semantic-color-border-subtle, #e2e8f0); }
.ops-select, .ops-input, .ops-textarea, .ops-btn { font-size: 0.8125rem; color: var(--semantic-color-text-primary, #0f172a); background: var(--semantic-color-surface-card, #fff); border: 1px solid var(--semantic-color-border-control, #cbd5e1); border-radius: 6px; padding: 6px 10px; }
.ops-select { min-width: 150px; }
.ops-input { flex: 1; min-width: 220px; }
.ops-textarea { width: 100%; box-sizing: border-box; }
.ops-btn { padding: 6px 12px; font-weight: 500; cursor: pointer; }
.ops-btn-primary { background: #1e293b; border-color: #1e293b; color: #fff; }
.ops-btn:disabled { opacity: 0.55; cursor: not-allowed; }
.ops-table-wrap { overflow-x: auto; }
.ops-table { width: 100%; border-collapse: collapse; text-align: left; font-size: 0.8125rem; }
.ops-table th { padding: 10px 16px; font-size: 0.6875rem; font-weight: 600; text-transform: uppercase; letter-spacing: 0.04em; color: var(--semantic-color-text-secondary, #475569); background: var(--semantic-color-surface-header, #f8fafc); border-bottom: 1px solid var(--semantic-color-border-subtle, #e2e8f0); }
.ops-table td { padding: 12px 16px; border-bottom: 1px solid var(--semantic-color-border-subtle, #e2e8f0); color: var(--semantic-color-text-secondary, #334155); }
.primary-cell, .drawer-summary dd, .drawer-label { font-weight: 500; color: var(--semantic-color-text-primary, #0f172a); }
.num-col { text-align: right; }
.tabular-nums { font-variant-numeric: tabular-nums; }
.outcome-text, .drawer-summary dt, .drawer-label { font-weight: 600; }
.outcome-delivered { color: #047857; }
.outcome-retry { color: #b45309; }
.outcome-failed { color: #be123c; }
.outcome-pending, .drawer-summary dt { color: #475569; }
.error-cell { max-width: 320px; }
.ops-state { display: flex; align-items: center; gap: 8px; padding: 32px 16px; font-size: 0.875rem; }
.ops-state-error { color: #b91c1c; }
.ops-banner { margin: 12px 0; padding: 10px 14px; border-radius: 6px; font-size: 0.8125rem; }
.ops-banner-success { background: #ecfdf5; border: 1px solid #a7f3d0; color: #065f46; }
.ops-banner-error { background: #fef2f2; border: 1px solid #fecaca; color: #991b1b; }
.drawer-body, .drawer-summary { margin: 0; display: flex; flex-direction: column; gap: 12px; font-size: 0.8125rem; }
.drawer-summary dd { margin: 2px 0 0; }
.drawer-footer { display: flex; justify-content: flex-end; gap: 8px; }
.sr-only { position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden; clip: rect(0, 0, 0, 0); white-space: nowrap; border: 0; }
</style>
