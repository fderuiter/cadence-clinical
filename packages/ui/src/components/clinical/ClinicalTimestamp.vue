<template>
  <span
    v-if="isDualMode"
    class="clinical-timestamp clinical-timestamp--dual"
    data-testid="clinical-timestamp-dual"
  >
    <span v-if="occurredAt" class="clinical-timestamp__entry">
      <span class="clinical-timestamp__label">{{ occurredLabel }}:</span>
      <time
        class="clinical-timestamp__value"
        :datetime="occurredAt"
        data-testid="clinical-timestamp-occurred"
      >
        {{ formattedOccurred }}
      </time>
    </span>
    <span v-if="recordedAt" class="clinical-timestamp__entry">
      <span class="clinical-timestamp__label">{{ recordedLabel }}:</span>
      <time
        class="clinical-timestamp__value"
        :datetime="recordedAt"
        data-testid="clinical-timestamp-recorded"
      >
        {{ formattedRecorded }}
      </time>
    </span>
  </span>
  <span v-else class="clinical-timestamp" data-testid="clinical-timestamp">
    <span v-if="label" class="clinical-timestamp__label">{{ label }}:</span>
    <time v-if="value" class="clinical-timestamp__value" :datetime="value">
      {{ formattedSingle }}
    </time>
    <span v-else class="clinical-timestamp__fallback">{{ fallback }}</span>
  </span>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { formatClinicalInstant } from "../../clinical/temporal";

const props = withDefaults(
  defineProps<{
    /** Single timestamp mode: ISO-8601 instant or partial date (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`). */
    value?: string | null;
    /** Optional IANA timezone for single mode (e.g. `America/New_York`, `UTC`). */
    timeZone?: string | null;
    /** Optional source UTC offset in minutes for single mode. */
    sourceOffsetMinutes?: number | null;
    /** Optional inline label prefix for single mode. */
    label?: string;
    /** Dual Event/Receipt mode: clinical occurrence timestamp (`occurred_valid` / `observed_at`). */
    occurredAt?: string | null;
    /** Dual mode: optional IANA timezone for clinical occurrence timestamp. */
    occurredTimeZone?: string | null;
    /** Dual mode: optional source UTC offset in minutes for clinical occurrence timestamp. */
    occurredOffsetMinutes?: number | null;
    /** Dual mode: label for clinical occurrence timestamp (defaults to `"Occurred"`). */
    occurredLabel?: string;
    /** Dual Event/Receipt mode: system receipt timestamp (`recorded` / `recorded_at`). */
    recordedAt?: string | null;
    /** Dual mode: optional IANA timezone for system receipt timestamp. */
    recordedTimeZone?: string | null;
    /** Dual mode: optional source UTC offset in minutes for system receipt timestamp. */
    recordedOffsetMinutes?: number | null;
    /** Dual mode: label for system receipt timestamp (defaults to `"Recorded"`). */
    recordedLabel?: string;
    /** BCP-47 locale tag (defaults to `"en-US"`). */
    locale?: string;
    /** Include seconds when formatting full instants. */
    includeSeconds?: boolean;
    /** Show `(source UTC±HH:MM)` annotation when source offset minutes are provided. */
    showSourceOffset?: boolean;
    /** Placeholder when timestamp is null/empty. */
    fallback?: string;
  }>(),
  {
    value: null,
    timeZone: null,
    sourceOffsetMinutes: null,
    label: "",
    occurredAt: null,
    occurredTimeZone: null,
    occurredOffsetMinutes: null,
    occurredLabel: "Occurred",
    recordedAt: null,
    recordedTimeZone: null,
    recordedOffsetMinutes: null,
    recordedLabel: "Recorded",
    locale: "en-US",
    includeSeconds: false,
    showSourceOffset: false,
    fallback: "—",
  }
);

const isDualMode = computed(
  () => Boolean(props.occurredAt) || Boolean(props.recordedAt)
);

const formattedSingle = computed(() =>
  formatClinicalInstant(props.value, {
    timeZone: props.timeZone,
    sourceOffsetMinutes: props.sourceOffsetMinutes,
    locale: props.locale,
    includeSeconds: props.includeSeconds,
    showSourceOffset: props.showSourceOffset,
    fallback: props.fallback,
  })
);

const formattedOccurred = computed(() =>
  formatClinicalInstant(props.occurredAt, {
    timeZone: props.occurredTimeZone,
    sourceOffsetMinutes: props.occurredOffsetMinutes,
    locale: props.locale,
    includeSeconds: props.includeSeconds,
    showSourceOffset: props.showSourceOffset,
    fallback: props.fallback,
  })
);

const formattedRecorded = computed(() =>
  formatClinicalInstant(props.recordedAt, {
    timeZone: props.recordedTimeZone,
    sourceOffsetMinutes: props.recordedOffsetMinutes,
    locale: props.locale,
    includeSeconds: props.includeSeconds,
    showSourceOffset: props.showSourceOffset,
    fallback: props.fallback,
  })
);
</script>

<style scoped>
.clinical-timestamp {
  display: inline-flex;
  align-items: baseline;
  flex-wrap: wrap;
  gap: 4px;
  color: var(--semantic-color-text-primary, #1f2937);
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
  color: var(--semantic-color-text-secondary, #475569);
}

.clinical-timestamp__value {
  font-variant-numeric: tabular-nums;
  color: var(--semantic-color-text-primary, #1f2937);
}

.clinical-timestamp__fallback {
  color: var(--semantic-color-text-secondary, #475569);
}
</style>
