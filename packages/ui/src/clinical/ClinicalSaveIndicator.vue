<script setup lang="ts">
import { computed } from "vue";

import type { EcrfState } from "../workflows";

const props = defineProps<{ state: EcrfState<unknown> }>();
const labels = {
  loading: "Loading…",
  "load-failed": "Could not load the record.",
  editing: "Unsaved changes",
  validating: "Validating…",
  saving: "Saving…",
  saved: "Saved",
  conflict:
    "This record changed on the server. Review the latest version before saving.",
  failed: "Save failed.",
} satisfies Record<EcrfState<unknown>["status"], string>;
const hasStatus = computed(
  () => props.state.status !== "editing" || props.state.dirty
);
</script>

<template>
  <div class="save-indicator" role="status" aria-atomic="true">
    <template v-if="hasStatus">
      {{ labels[state.status] }}
      <template v-if="state.status === 'saved'">
        <span> · Revision {{ state.snapshot.revision.version }} · </span>
        <time :datetime="state.snapshot.revision.recordedAt">{{
          state.snapshot.revision.recordedAt
        }}</time>
      </template>
      <template v-if="'message' in state"> {{ state.message }}</template>
    </template>
  </div>
</template>

<style scoped>
.save-indicator {
  color: var(--semantic-color-text-muted);
  background: var(--semantic-color-surface);
  font-variant-numeric: var(--semantic-font-variant-numeric-tabular);
}
</style>
