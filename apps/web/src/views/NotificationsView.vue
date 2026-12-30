<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalTimestamp } from "ui/clinical";
import {
  ClinicalDataTable,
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
import {
  deliveryColumns,
  extractStatus,
  formatChannelLabel,
  formatEventLabel,
  formatOutcomeLabel,
  formatQuarantineReason,
  formatRecipientLabel,
  formatStreamLabel,
  outcomeClass,
  quarantineColumns,
} from "./notificationsFormatters";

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

const deliveriesErrorStatus = computed(() =>
  extractStatus(deliveriesQuery.error.value)
);
const quarantineErrorStatus = computed(() =>
  extractStatus(quarantineQuery.error.value)
);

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
      <ClinicalDataTable
        v-else
        table-id="recipient-deliveries-table"
        :columns="deliveryColumns"
        :data="filteredDeliveries"
        row-key="delivery_id"
        caption="Recipient notification deliveries"
        :hide-header="true"
        :plain="true"
        :page-size="100"
      >
        <template #cell-event_type="{ row }">
          <span class="primary-cell">{{
            formatEventLabel(row.event_type)
          }}</span>
        </template>
        <template #cell-endpoint="{ row }">
          {{ formatRecipientLabel(row.endpoint) }}
        </template>
        <template #cell-channel_kind="{ row }">
          {{ formatChannelLabel(row.channel_kind) }}
        </template>
        <template #cell-status="{ row }">
          <span :class="['outcome-text', outcomeClass(row.status)]">
            {{ formatOutcomeLabel(row.status) }}
          </span>
        </template>
        <template #cell-attempts="{ row }">
          <span class="tabular-nums"
            >{{ row.attempts }} / {{ row.max_attempts }}</span
          >
        </template>
        <template #cell-next_attempt_at="{ row }">
          <ClinicalTimestamp
            :value="
              row.next_attempt_at ||
              row.delivered_at ||
              row.failed_at ||
              row.eligible_at
            "
            :label="row.status === 'RetryScheduled' ? 'Retry' : undefined"
          />
        </template>
        <template #cell-last_error="{ row }">
          <span class="error-cell">{{ row.last_error || "—" }}</span>
        </template>
      </ClinicalDataTable>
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
      <ClinicalDataTable
        v-else
        table-id="quarantined-outbox-table"
        :columns="quarantineColumns"
        :data="filteredQuarantine"
        row-key="quarantine_id"
        caption="Quarantined outbox events"
        :hide-header="true"
        :plain="true"
        :page-size="100"
      >
        <template #cell-stream_key="{ row }">
          <span class="primary-cell">{{
            formatStreamLabel(row.stream_key)
          }}</span>
        </template>
        <template #cell-event_type="{ row }">
          {{ formatEventLabel(row.event_type) }}
        </template>
        <template #cell-attempts="{ row }">
          <span class="tabular-nums">{{ row.attempts }}</span>
        </template>
        <template #cell-reason="{ row }">
          {{ formatQuarantineReason(row.reason) }}
        </template>
        <template #cell-quarantined_at="{ row }">
          <ClinicalTimestamp :value="row.quarantined_at" />
        </template>
        <template #cell-action="{ row }">
          <button
            type="button"
            class="ops-btn ops-btn-primary"
            @click="openRequeueDrawer(row)"
          >
            Requeue
          </button>
        </template>
      </ClinicalDataTable>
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

<style scoped src="./NotificationsView.css"></style>
