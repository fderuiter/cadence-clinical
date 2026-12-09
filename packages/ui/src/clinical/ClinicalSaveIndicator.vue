<script setup lang="ts">
import { computed } from "vue";

import type { EcrfState } from "../workflows";

const props = withDefaults(
  defineProps<{
    state: EcrfState<unknown>;
    reconciling?: boolean;
    timezone?: string;
    showActions?: boolean;
  }>(),
  {
    reconciling: false,
    timezone: "",
    showActions: true,
  }
);

const emit = defineEmits<{
  (e: "verify"): void;
  (e: "retry"): void;
}>();

const labels = {
  loading: "Loading…",
  "load-failed": "Could not load the record.",
  editing: "Unsaved changes",
  validating: "Validating…",
  saving: "Saving…",
  saved: "Saved",
  uncertain: "Save status unconfirmed",
  conflict:
    "This record changed on the server. Review the latest version before saving.",
  failed: "Save failed.",
} satisfies Record<EcrfState<unknown>["status"], string>;

const hasStatus = computed(
  () => props.state.status !== "editing" || props.state.dirty
);

const effectiveTimezone = computed(() => {
  if (props.state.status === "uncertain" && props.state.timezone) {
    return props.state.timezone;
  }
  return props.timezone || "";
});

const uncertainTimestamp = computed(() => {
  if (props.state.status !== "uncertain" || !props.state.attemptedAt) {
    return "";
  }
  return effectiveTimezone.value
    ? `${props.state.attemptedAt} ${effectiveTimezone.value}`
    : props.state.attemptedAt;
});
</script>

<template>
  <div
    :class="[
      'save-indicator',
      state.status === 'uncertain' ? 'save-indicator--uncertain' : null,
    ]"
    role="status"
    aria-live="polite"
    aria-atomic="true"
  >
    <template v-if="hasStatus">
      <div class="save-indicator__copy">
        <span class="save-indicator__label">{{ labels[state.status] }}</span>
        <template v-if="state.status === 'saved'">
          <span> · Revision {{ state.snapshot.revision.version }} · </span>
          <time :datetime="state.snapshot.revision.recordedAt">{{
            state.snapshot.revision.recordedAt
          }}</time>
          <span v-if="effectiveTimezone"> {{ effectiveTimezone }}</span>
        </template>
        <template v-else-if="state.status === 'uncertain'">
          <span v-if="state.message"> — {{ state.message }}</span>
          <template v-if="uncertainTimestamp">
            <span> · Last attempt </span>
            <time :datetime="state.attemptedAt">{{ uncertainTimestamp }}</time>
          </template>
        </template>
        <template v-else-if="'message' in state"> {{ state.message }}</template>
      </div>
      <div
        v-if="state.status === 'uncertain' && showActions !== false"
        class="save-indicator__actions"
      >
        <button
          type="button"
          class="save-indicator__verify-btn"
          :disabled="reconciling"
          @click="emit('verify')"
        >
          {{ reconciling ? "Verifying…" : "Verify status" }}
        </button>
        <button
          type="button"
          class="save-indicator__retry-btn"
          :disabled="reconciling"
          @click="emit('retry')"
        >
          Retry save
        </button>
      </div>
    </template>
  </div>
</template>

<style scoped>
.save-indicator {
  color: var(--semantic-color-text-muted);
  background: var(--semantic-color-surface);
  font-variant-numeric: var(--semantic-font-variant-numeric-tabular);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--spacing-sm);
}

.save-indicator--uncertain {
  color: var(--semantic-color-text);
  background: var(--semantic-color-warning-bg-soft);
  border: 1px solid var(--semantic-color-warning-border);
  border-left: 4px solid var(--semantic-color-warning-border-strong);
  border-radius: 0 var(--radius-sm) var(--radius-sm) 0;
  padding: var(--spacing-xs) var(--spacing-sm);
}

.save-indicator__copy {
  font-size: var(--font-size-xs);
  line-height: 1.5;
}

.save-indicator__label {
  font-weight: 600;
}

.save-indicator__actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--spacing-xs);
  flex-shrink: 0;
}

.save-indicator__verify-btn {
  background: transparent;
  border: 1px solid transparent;
  border-radius: var(--radius-sm);
  color: var(--semantic-color-text);
  font-size: var(--font-size-xs);
  font-weight: 600;
  padding: var(--spacing-2xs) var(--spacing-xs);
  text-decoration: underline;
  text-underline-offset: 2px;
  cursor: pointer;
}

.save-indicator__verify-btn:hover:not(:disabled) {
  color: var(--semantic-color-warning-text-dark);
}

.save-indicator__retry-btn {
  background: var(--semantic-color-surface);
  border: 1px solid var(--semantic-color-warning-border);
  border-radius: var(--radius-sm);
  color: var(--semantic-color-text);
  font-size: var(--font-size-xs);
  font-weight: 600;
  padding: var(--spacing-2xs) var(--spacing-sm);
  cursor: pointer;
}

.save-indicator__retry-btn:hover:not(:disabled) {
  background: var(--semantic-color-warning-bg-badge);
}

.save-indicator__verify-btn:disabled,
.save-indicator__retry-btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}
</style>
