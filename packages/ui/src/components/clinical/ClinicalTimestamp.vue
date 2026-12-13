<template>
  <span
    :class="['clinical-timestamp', isDualMode && 'clinical-timestamp--dual']"
    :data-testid="isDualMode ? 'clinical-timestamp-dual' : 'clinical-timestamp'"
  >
    <template v-if="isDualMode">
      <span v-if="occurredAt" class="clinical-timestamp__entry">
        <span class="clinical-timestamp__label">{{ occurredLabel }}:</span>
        <time
          class="clinical-timestamp__value"
          :datetime="occurredAt"
          data-testid="clinical-timestamp-occurred"
        >
          {{ fmt(occurredAt, occurredTimeZone, occurredOffsetMinutes) }}
        </time>
      </span>
      <span v-if="recordedAt" class="clinical-timestamp__entry">
        <span class="clinical-timestamp__label">{{ recordedLabel }}:</span>
        <time
          class="clinical-timestamp__value"
          :datetime="recordedAt"
          data-testid="clinical-timestamp-recorded"
        >
          {{ fmt(recordedAt, recordedTimeZone, recordedOffsetMinutes) }}
        </time>
      </span>
    </template>
    <template v-else>
      <span v-if="label" class="clinical-timestamp__label">{{ label }}:</span>
      <time v-if="value" class="clinical-timestamp__value" :datetime="value">
        {{ fmt(value, timeZone, sourceOffsetMinutes) }}
      </time>
      <span v-else class="clinical-timestamp__fallback">{{ fallback }}</span>
    </template>
  </span>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { formatClinicalInstant } from "../../clinical/temporal";

const props = withDefaults(
  defineProps<{
    value?: string | null;
    timeZone?: string | null;
    sourceOffsetMinutes?: number | null;
    label?: string;
    occurredAt?: string | null;
    occurredTimeZone?: string | null;
    occurredOffsetMinutes?: number | null;
    occurredLabel?: string;
    recordedAt?: string | null;
    recordedTimeZone?: string | null;
    recordedOffsetMinutes?: number | null;
    recordedLabel?: string;
    locale?: string;
    includeSeconds?: boolean;
    showSourceOffset?: boolean;
    fallback?: string;
  }>(),
  {
    occurredLabel: "Occurred",
    recordedLabel: "Recorded",
    locale: "en-US",
    fallback: "—",
  }
);

const isDualMode = computed(() =>
  Boolean(props.occurredAt || props.recordedAt)
);

const fmt = (
  iso?: string | null,
  timeZone?: string | null,
  sourceOffsetMinutes?: number | null
) =>
  formatClinicalInstant(iso, {
    timeZone,
    sourceOffsetMinutes,
    locale: props.locale,
    includeSeconds: props.includeSeconds,
    showSourceOffset: props.showSourceOffset,
    fallback: props.fallback,
  });
</script>

<style scoped>
.clinical-timestamp {
  display: inline-flex;
  align-items: baseline;
  flex-wrap: wrap;
  gap: 4px;
  color: var(--semantic-color-text);
  font-variant-numeric: tabular-nums;
}

.clinical-timestamp--dual {
  gap: 4px 12px;
}

.clinical-timestamp__entry {
  display: inline-flex;
  align-items: baseline;
  gap: 4px;
}

.clinical-timestamp__label {
  font-weight: 600;
  color: var(--semantic-color-text-secondary);
}

.clinical-timestamp__value {
  font-variant-numeric: tabular-nums;
  color: var(--semantic-color-text);
}

.clinical-timestamp__fallback {
  color: var(--semantic-color-text-secondary);
}
</style>
