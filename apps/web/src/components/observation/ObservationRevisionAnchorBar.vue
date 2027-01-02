<template>
  <div class="observation-revisions-header">
    <h3>Revisions</h3>
    <div
      v-if="availableRevisions.length > 1"
      class="observation-revision-anchor"
    >
      <label for="observation-revision-anchor">History as of</label>
      <select
        id="observation-revision-anchor"
        data-testid="observation-revision-anchor"
        :value="selectedRevision ?? ''"
        :disabled="loading"
        @change="onSelect"
      >
        <option value="">Current (rev {{ currentRevisionNumber }})</option>
        <option
          v-for="revNum in availableRevisions"
          :key="revNum"
          :value="String(revNum)"
        >
          Revision {{ revNum }}
        </option>
      </select>
      <button
        v-if="selectedRevision !== null"
        type="button"
        class="btn-secondary"
        data-testid="observation-revision-anchor-reset"
        @click="$emit('reset')"
      >
        Reset to current
      </button>
    </div>
  </div>
  <p
    v-if="activeAsOfRevision !== null"
    data-testid="observation-history-anchor-banner"
    class="observation-sdv-warning tabular-nums"
    role="status"
  >
    Viewing history as of revision {{ activeAsOfRevision }} (predecessor
    revisions only).
  </p>
  <p v-if="error" class="observation-error-summary" role="alert">
    {{ error }}
  </p>
</template>

<script setup lang="ts">
defineProps<{
  currentRevisionNumber: number;
  availableRevisions: number[];
  selectedRevision: number | null;
  activeAsOfRevision: number | null;
  loading: boolean;
  error: string | null;
}>();

const emit = defineEmits<{
  (e: "select", revision: number | null): void;
  (e: "reset"): void;
}>();

function onSelect(event: Event) {
  const raw = (event.target as HTMLSelectElement | null)?.value ?? "";
  if (!raw) {
    emit("select", null);
    return;
  }
  const parsed = Number.parseInt(raw, 10);
  emit("select", Number.isFinite(parsed) && parsed >= 1 ? parsed : null);
}
</script>

<style scoped>
.observation-revisions-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
}

.observation-revision-anchor {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
}
</style>
