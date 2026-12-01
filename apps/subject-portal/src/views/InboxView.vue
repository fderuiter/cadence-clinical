<template>
  <section
    id="view-inbox"
    class="portal-view"
    :class="{ active: ui.currentView === 'view-inbox' }"
    :hidden="ui.currentView !== 'view-inbox'"
    :inert="ui.currentView !== 'view-inbox' || undefined"
    :role="hasInboxTab ? 'tabpanel' : 'region'"
    :aria-labelledby="hasInboxTab ? 'btn-tab-btn-inbox' : undefined"
    :aria-label="hasInboxTab ? undefined : 'My Notification Inbox'"
    tabindex="0"
  >
    <div class="view-header">
      <h1 id="inbox-view-heading" tabindex="-1">My Notification Inbox</h1>
      <p>
        Receive reminders, alerts, and system notifications regarding your trial
        schedule.
      </p>
    </div>

    <SiteContactLinks
      id="inbox-site-contacts"
      class="inbox-support-banner"
      heading="Study Site Coordinator Support"
      region-label="Inbox study site coordinator contacts"
    />

    <!-- Persistent Live Status Announcer -->
    <ClinicalLiveRegion
      region-id="inbox-live-announcer"
      variant="sr-only"
      politeness="polite"
      :message="inboxPoliteMessage"
    />

    <!-- Inbox Loading Placeholder -->
    <div
      id="inbox-loading"
      class="loading-state"
      role="status"
      aria-live="polite"
      aria-atomic="true"
      style="display: none"
    >
      Loading notifications...
    </div>

    <!-- Inbox Failure Container -->
    <div
      id="inbox-failure"
      class="card error-state inbox-failure-card"
      style="display: none"
    >
      <ClinicalLiveRegion
        region-id="inbox-failure-alert"
        variant="inline"
        politeness="assertive"
        tone="error"
        :active="true"
      >
        <div class="inbox-failure-copy">
          <p class="inbox-failure-title">Failed to load notifications.</p>
          <p id="inbox-error-msg" class="inbox-failure-msg">Unknown error</p>
        </div>
        <template #actions>
          <button
            id="btn-retry-inbox"
            type="button"
            class="btn btn-primary"
            style="min-height: 48px"
          >
            Retry
          </button>
        </template>
      </ClinicalLiveRegion>
    </div>

    <div id="inbox-container" class="inbox-list">
      <div class="loading-state">Loading notifications...</div>
    </div>
  </section>
</template>

<script setup>
import { computed, watch } from "vue";
import { ClinicalLiveRegion, useStatusAnnouncer } from "ui";
import SiteContactLinks from "../components/SiteContactLinks.vue";
import { isScreenAvailable } from "../router/availability.js";
import { useSessionStore } from "../stores/session.js";
import { state } from "../stores/state.js";
import { useUiStore } from "../stores/ui.js";
import { isDemoModeActive } from "../utils/demoMode.js";

const ui = useUiStore();
const session = useSessionStore();

const inboxSummary = computed(() => {
  if (state.notificationsLoading) {
    return "Loading notifications...";
  }
  if (state.notificationsError) {
    return "";
  }
  const total = Array.isArray(state.notifications)
    ? state.notifications.length
    : 0;
  const unread = Array.isArray(state.notifications)
    ? state.notifications.filter((n) => !n.is_read).length
    : 0;
  if (total === 0) {
    return "No notifications found.";
  }
  return `${total} ${total === 1 ? "notification" : "notifications"}, ${unread} unread.`;
});

const {
  politeMessage: inboxPoliteMessage,
  announcePolite: announceInboxStatus,
} = useStatusAnnouncer({
  debounceMs: 100,
  initialPolite: inboxSummary.value,
});

watch(
  () => [
    ui.currentView,
    state.notificationsLoading,
    state.notificationsError,
    state.notifications?.length,
    state.unreadCount,
  ],
  () => {
    if (ui.currentView === "view-inbox" && inboxSummary.value) {
      announceInboxStatus(inboxSummary.value, { immediate: true });
    }
  }
);

const hasInboxTab = computed(() => {
  void session.session?.isDemoMode;
  void session.session?.token;
  void session.session?.userId;
  void session.session?.isOfflineMode;
  return isDemoModeActive() || isScreenAvailable("inbox");
});
</script>
