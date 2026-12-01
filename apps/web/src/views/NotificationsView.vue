<template>
  <div id="section-notifications" class="dashboard-section active">
    <div class="section-header">
      <h1>Notifications & Action-Items</h1>
      <p>
        Authorized notification and task management queue with 21 CFR Part 11
        compliant state transitions.
      </p>
    </div>

    <!-- Filters Row -->
    <div class="card" style="margin-bottom: 24px">
      <div
        style="display: flex; gap: 16px; align-items: flex-end; flex-wrap: wrap"
      >
        <div class="form-group" style="flex: 1; min-width: 150px">
          <label
            for="filter-category"
            style="margin-bottom: 6px; font-weight: 600; font-size: 0.85rem"
            >Category</label
          >
          <select
            id="filter-category"
            v-model="store.filters.category"
            style="
              width: 100%;
              padding: 8px;
              border: 1px solid var(--border);
              border-radius: 6px;
            "
            @change="onFilterChange"
          >
            <option value="">All Categories</option>
            <option value="ALERTS">ALERTS</option>
            <option value="SYSTEM">SYSTEM</option>
            <option value="ACTION_ITEMS">ACTION_ITEMS</option>
          </select>
        </div>
        <div class="form-group" style="flex: 1; min-width: 150px">
          <label
            for="filter-priority"
            style="margin-bottom: 6px; font-weight: 600; font-size: 0.85rem"
            >Priority</label
          >
          <select
            id="filter-priority"
            v-model="store.filters.priority"
            style="
              width: 100%;
              padding: 8px;
              border: 1px solid var(--border);
              border-radius: 6px;
            "
            @change="onFilterChange"
          >
            <option value="">All Priorities</option>
            <option value="LOW">LOW</option>
            <option value="MEDIUM">MEDIUM</option>
            <option value="HIGH">HIGH</option>
            <option value="CRITICAL">CRITICAL</option>
          </select>
        </div>
        <div class="form-group" style="flex: 1; min-width: 150px">
          <label
            for="filter-status"
            style="margin-bottom: 6px; font-weight: 600; font-size: 0.85rem"
            >Status</label
          >
          <select
            id="filter-status"
            v-model="store.filters.status"
            style="
              width: 100%;
              padding: 8px;
              border: 1px solid var(--border);
              border-radius: 6px;
            "
            @change="onFilterChange"
          >
            <option value="">All Statuses</option>
            <option value="OPEN">OPEN</option>
            <option value="ACKNOWLEDGED">ACKNOWLEDGED</option>
            <option value="RESOLVED">RESOLVED</option>
          </select>
        </div>
        <button
          id="btn-reset-filters"
          class="btn"
          style="padding: 8px 16px"
          @click="resetFilters"
        >
          Reset Filters
        </button>
      </div>
    </div>

    <!-- Persistent Status Strip / Announcer -->
    <ClinicalLiveRegion
      region-id="notifications-live-status"
      variant="strip"
      :tone="
        store.errorStatus === 403 || store.error
          ? 'error'
          : store.loading
            ? 'info'
            : store.notifications.length === 0
              ? 'warning'
              : 'success'
      "
      :politeness="
        store.errorStatus === 403 || store.error ? 'assertive' : 'polite'
      "
      :active="Boolean(notificationsLiveMessage)"
      :message="notificationsLiveMessage"
      style="margin-bottom: 16px"
    >
      <template v-if="store.error && store.errorStatus !== 403" #actions>
        <button
          type="button"
          class="btn btn-secondary btn-sm"
          @click="store.fetchNotifications()"
        >
          Retry
        </button>
      </template>
    </ClinicalLiveRegion>

    <!-- Status Banners -->
    <!-- Loading State -->
    <div
      v-if="store.loading"
      id="notifications-loading"
      style="text-align: center; padding: 48px"
    >
      <span
        style="font-size: 1.2rem; color: var(--semantic-color-text-secondary)"
        >Loading notifications...</span
      >
    </div>

    <!-- 403 Forbidden State -->
    <div
      v-else-if="store.errorStatus === 403"
      id="notifications-error-403"
      class="card"
      style="
        border-left: 4px solid var(--error);
        background-color: var(--error-bg);
        padding: 24px;
      "
    >
      <div style="display: flex; gap: 16px; align-items: flex-start">
        <span style="font-size: 2rem"
          ><ClinicalIcon name="x-circle" :size="16"
        /></span>
        <div>
          <h2
            style="
              color: var(--error);
              font-weight: bold;
              font-size: 1.15rem;
              margin: 0 0 8px;
            "
          >
            Access Denied (403 Forbidden)
          </h2>
          <p style="color: var(--neutral-dark); font-size: 0.95rem">
            You do not have the required permissions or context to access these
            notification resources.
          </p>
        </div>
      </div>
    </div>

    <!-- Generic Error State -->
    <div
      v-else-if="store.error"
      id="notifications-error-generic"
      class="card"
      style="
        border-left: 4px solid var(--warning);
        background-color: var(--warning-bg);
        padding: 24px;
      "
    >
      <div style="display: flex; gap: 16px; align-items: flex-start">
        <span style="font-size: 2rem"
          ><ClinicalIcon name="alert-triangle" :size="16"
        /></span>
        <div>
          <h2
            style="
              color: var(--warning);
              font-weight: bold;
              font-size: 1.15rem;
              margin: 0 0 8px;
            "
          >
            Failed to Load Notifications
          </h2>
          <p style="color: var(--neutral-dark); font-size: 0.95rem">
            {{ store.error }}
          </p>
        </div>
      </div>
    </div>

    <!-- Empty State -->
    <div
      v-else-if="store.notifications.length === 0"
      id="notifications-empty"
      class="card"
      style="
        text-align: center;
        padding: 48px;
        color: var(--semantic-color-text-secondary);
        font-style: italic;
      "
    >
      No notifications found matching the active filters.
    </div>

    <!-- Notifications List -->
    <div
      v-else
      id="notifications-list"
      style="display: flex; flex-direction: column; gap: 16px"
    >
      <div
        v-for="notif in store.notifications"
        :key="notif.id"
        class="card notification-card"
        style="
          display: flex;
          flex-direction: column;
          gap: 12px;
          border-left: 5px solid var(--accent);
        "
      >
        <div
          style="
            display: flex;
            justify-content: space-between;
            align-items: flex-start;
            flex-wrap: wrap;
            gap: 12px;
          "
        >
          <div style="display: flex; gap: 8px; flex-wrap: wrap">
            <span
              class="badge category-badge"
              style="
                background-color: var(--semantic-badge-draft-bg);
                color: var(--semantic-badge-draft-text);
                border: 1px solid var(--semantic-badge-draft-border);
              "
              >{{ notif.category }}</span
            >
            <span
              class="badge priority-badge"
              :style="getPriorityStyle(notif.priority)"
              >{{ notif.priority }}</span
            >
            <span
              class="badge status-badge"
              :style="getStatusStyle(notif.status)"
              >{{ notif.status }}</span
            >
            <span
              class="badge delivery-badge"
              style="
                background-color: var(--semantic-color-surface-header);
                color: var(--semantic-color-text-secondary);
                border-color: var(--semantic-color-border-control);
              "
              >{{ notif.delivery_state }}</span
            >
          </div>
          <span
            class="timestamp"
            style="
              font-size: 0.8rem;
              color: var(--semantic-color-text-secondary);
            "
            >{{ formatTimestamp(notif.created_at) }}</span
          >
        </div>

        <div
          class="message-content"
          style="
            font-size: 1.05rem;
            font-weight: 500;
            color: var(--text-main);
            word-break: break-word;
          "
        >
          {{ notif.message_content }}
        </div>

        <div
          style="
            font-size: 0.85rem;
            color: var(--semantic-color-text-secondary);
            display: flex;
            flex-direction: column;
            gap: 4px;
          "
        >
          <div class="target-context">
            <strong>Recipient Context:</strong>
            <span v-if="notif.recipient_user_id || notif.recipient_role">
              <span v-if="notif.recipient_user_id" style="margin-right: 12px"
                >User: <code>{{ notif.recipient_user_id }}</code></span
              >
              <span v-if="notif.recipient_role"
                >Role: <code>{{ notif.recipient_role }}</code></span
              >
            </span>
            <span
              v-else
              class="global-indicator"
              style="
                font-style: italic;
                color: var(--semantic-color-text-secondary);
              "
              >Global / Broadcast</span
            >
          </div>
          <div v-if="notif.related_entity_id" class="linkage">
            <strong>Related:</strong>
            <code
              >{{ notif.related_entity_type }} ({{
                notif.related_entity_id
              }})</code
            >
          </div>
        </div>

        <!-- Action Controls -->
        <div
          style="
            display: flex;
            justify-content: flex-end;
            gap: 12px;
            margin-top: 8px;
            border-top: 1px dashed var(--border);
            padding-top: 12px;
          "
        >
          <button
            class="btn btn-goto"
            style="
              padding: 6px 12px;
              font-size: 0.8rem;
              background-color: var(--semantic-color-surface-header);
              border: 1px solid var(--semantic-color-text-secondary);
              color: var(--primary);
            "
            @click="goToTarget(notif)"
          >
            Go to Target
          </button>
          <button
            v-if="notif.status === 'OPEN'"
            class="btn btn-acknowledge"
            style="padding: 6px 12px; font-size: 0.8rem"
            @click="openActionModal(notif, 'acknowledge')"
          >
            Acknowledge
          </button>
          <button
            v-if="notif.status === 'OPEN' || notif.status === 'ACKNOWLEDGED'"
            class="btn btn-primary btn-resolve"
            style="padding: 6px 12px; font-size: 0.8rem"
            @click="openActionModal(notif, 'resolve')"
          >
            Resolve
          </button>
        </div>
      </div>
    </div>

    <!-- Justification Modal -->
    <ClinicalModal
      v-model="showModal"
      :teleport="false"
      overlay-id="justification-modal"
      dialog-class="modal"
      title="21 CFR Part 11 Justification Reason Required"
      @close="closeModal"
    >
      <p
        style="
          font-size: 0.9rem;
          color: var(--semantic-color-text-secondary);
          margin-bottom: 12px;
        "
      >
        To complete this transition, you must provide a justification change
        reason:
      </p>

      <!-- Inline Modal Error Banner -->
      <ClinicalLiveRegion
        region-id="modal-error"
        variant="banner"
        tone="error"
        politeness="assertive"
        :active="Boolean(modalError)"
        :message="modalError || ''"
        style="margin-bottom: 12px"
      />

      <div class="form-group" style="margin-bottom: 12px">
        <label
          for="modal-reason-select"
          style="display: block; margin-bottom: 4px; font-weight: 600"
          >Standard Reason</label
        >
        <select
          id="modal-reason-select"
          v-model="selectedReason"
          style="
            width: 100%;
            padding: 8px;
            border: 1px solid var(--border);
            border-radius: 6px;
          "
        >
          <option value="Action completed successfully">
            Action completed successfully
          </option>
          <option value="Notification reviewed and logged">
            Notification reviewed and logged
          </option>
          <option value="Clinical event acknowledged">
            Clinical event acknowledged
          </option>
          <option value="Corrective action documented">
            Corrective action documented
          </option>
          <option value="Other">Other (specify custom explanation)</option>
        </select>
      </div>

      <div class="form-group">
        <label
          for="modal-custom-reason"
          style="display: block; margin-bottom: 4px; font-weight: 600"
          >Custom Explanation</label
        >
        <textarea
          id="modal-custom-reason"
          v-model="customReason"
          placeholder="Provide details if required or if 'Other' is selected..."
          style="
            width: 100%;
            height: 80px;
            padding: 8px;
            border: 1px solid var(--border);
            border-radius: 6px;
            resize: none;
          "
        />
      </div>

      <template #footer>
        <button
          id="btn-cancel-modal"
          type="button"
          class="btn"
          @click="closeModal"
        >
          Cancel
        </button>
        <button
          id="btn-submit-modal"
          type="button"
          class="btn btn-primary"
          :disabled="!isReasonValid"
          @click="submitAction"
        >
          Confirm
        </button>
      </template>
    </ClinicalModal>
  </div>
</template>

<script setup>
import { onMounted, ref, computed, watch } from "vue";
import {
  ClinicalLiveRegion,
  ClinicalModal,
  ClinicalIcon,
  useStatusAnnouncer,
} from "ui";
import { useRouter } from "vue-router";
import { useNotificationsStore } from "../stores/notifications";

const store = useNotificationsStore();
const router = useRouter();

const getDeepLink = (notif) => {
  const category = (notif.category || "").toUpperCase();
  const entityType = (notif.related_entity_type || "").toUpperCase();

  // Try to find if there is an associated study/site/subject/visit context
  const studyId = notif.study_id || notif.studyId || "STUDY-USDM-001";
  const siteId = notif.site_id || notif.siteId || "SITE-001";
  const subjectId =
    notif.subject_id ||
    notif.subjectId ||
    notif.related_entity_id ||
    "SUBJ-001";
  const visitId = notif.visit_id || notif.visitId || "Screening";

  const query = { studyId, siteId, subjectId, visitId };

  if (
    category === "ECRF_QUERY" ||
    category === "DISCREPANCY" ||
    entityType === "FORM" ||
    entityType === "QUERY" ||
    category === "ALERTS"
  ) {
    return { name: "ecrf", query };
  } else if (
    category === "ETMF_EXPIRATION" ||
    category === "DOCUMENT" ||
    entityType === "DOCUMENT"
  ) {
    return { name: "etmf", query };
  } else if (
    category === "SITE_TICKET" ||
    category === "ACTION_ITEM" ||
    category === "ACTION_ITEMS" ||
    entityType === "TICKET"
  ) {
    return { name: "ctms", query };
  }

  return { name: "ctms", query };
};

const goToTarget = (notif) => {
  const target = getDeepLink(notif);
  router.push(target);
};

// Modal properties
const showModal = ref(false);
const selectedReason = ref("Action completed successfully");
const customReason = ref("");
const modalError = ref(null);
const currentNotif = ref(null);
const actionType = ref(null); // "acknowledge" or "resolve"

const onFilterChange = async () => {
  await store.fetchNotifications();
};

const resetFilters = async () => {
  store.filters.category = "";
  store.filters.priority = "";
  store.filters.status = "";
  await store.fetchNotifications();
};

// Style mapping helpers
const getPriorityStyle = (priority) => {
  switch (priority) {
    case "CRITICAL":
      return "background-color: var(--semantic-badge-error-bg); border-color: var(--semantic-badge-error-border); color: var(--semantic-badge-error-text);";
    case "HIGH":
      return "background-color: var(--semantic-color-orange-bg); border-color: var(--semantic-color-orange-border); color: var(--semantic-color-orange-text);";
    case "MEDIUM":
      return "background-color: var(--semantic-badge-warning-bg); border-color: var(--semantic-badge-warning-border); color: var(--semantic-badge-warning-text);";
    case "LOW":
    default:
      return "background-color: var(--semantic-badge-draft-bg); border-color: var(--semantic-badge-draft-border); color: var(--semantic-badge-draft-text);";
  }
};

const getStatusStyle = (status) => {
  switch (status) {
    case "RESOLVED":
      return "background-color: var(--semantic-badge-locked-bg); border-color: var(--semantic-badge-locked-border); color: var(--semantic-badge-locked-text);";
    case "ACKNOWLEDGED":
      return "background-color: var(--semantic-badge-verified-bg); border-color: var(--semantic-badge-verified-border); color: var(--semantic-badge-verified-text);";
    case "OPEN":
    default:
      return "background-color: var(--semantic-badge-frozen-bg); border-color: var(--semantic-badge-frozen-border); color: var(--semantic-badge-frozen-text);";
  }
};

const formatTimestamp = (created_at) => {
  if (!created_at) return "";
  try {
    const d = new Date(created_at);
    return d.toLocaleString();
  } catch {
    return created_at;
  }
};

// Modal action triggers
const openActionModal = (notif, action) => {
  currentNotif.value = notif;
  actionType.value = action;
  selectedReason.value = "Action completed successfully";
  customReason.value = "";
  modalError.value = null;
  showModal.value = true;
};

const closeModal = () => {
  showModal.value = false;
  currentNotif.value = null;
  actionType.value = null;
  modalError.value = null;
};

// Computed validation of change reason
const isReasonValid = computed(() => {
  if (selectedReason.value === "Other") {
    return customReason.value.trim().length > 0;
  }
  return selectedReason.value.trim().length > 0;
});

const submitAction = async () => {
  if (!isReasonValid.value) return;

  const reason =
    selectedReason.value === "Other"
      ? customReason.value.trim()
      : selectedReason.value.trim();
  modalError.value = null;

  try {
    if (actionType.value === "acknowledge") {
      await store.acknowledge(currentNotif.value.id, reason);
    } else if (actionType.value === "resolve") {
      await store.resolve(currentNotif.value.id, reason);
    }
    closeModal();
  } catch (err) {
    modalError.value =
      err.message ||
      "Action failed due to server transition validation constraints.";
  }
};

const {
  message: notificationsLiveMessage,
  announcePolite: announceNotificationsPolite,
  announceAssertive: announceNotificationsAssertive,
} = useStatusAnnouncer({ debounceMs: 150 });

watch(
  [
    () => store.loading,
    () => store.errorStatus,
    () => store.error,
    () => store.notifications.length,
    () => store.filters.category,
    () => store.filters.priority,
    () => store.filters.status,
  ],
  ([loading, errorStatus, error, count, cat, pri, st]) => {
    if (loading) {
      announceNotificationsPolite("Loading notifications...", {
        immediate: true,
      });
      return;
    }
    if (errorStatus === 403) {
      announceNotificationsAssertive(
        "Access Denied (403 Forbidden). You do not have permission to access these notification resources."
      );
      return;
    }
    if (error) {
      announceNotificationsAssertive(`Failed to load notifications: ${error}`);
      return;
    }
    const activeParts = [
      cat ? `Category ${cat}` : "",
      pri ? `Priority ${pri}` : "",
      st ? `Status ${st}` : "",
    ].filter(Boolean);
    if (count === 0) {
      announceNotificationsPolite(
        "No notifications found matching the active filters."
      );
      return;
    }
    announceNotificationsPolite(
      `Showing ${count} ${count === 1 ? "notification" : "notifications"}${activeParts.length ? ` (${activeParts.join(", ")})` : ""}.`
    );
  },
  { immediate: true }
);

onMounted(async () => {
  await store.fetchNotifications();
});
</script>

<style scoped>
.notification-card {
  transition:
    border-color 0.2s,
    background-color 0.2s;
}
.notification-card:hover {
  box-shadow: var(--shadow-sm);
  border-color: var(--accent-light) !important;
}
</style>
