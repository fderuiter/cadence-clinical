<template>
  <ClinicalFieldLayout
    :id="id"
    :label="label"
    :query="query"
    :grid-span="gridSpan"
    :error="error ?? undefined"
    :can-manage-queries="canManageQueries"
    :query-label="queryLabel"
    tag="div"
    extra-class="clinical-lookup-container"
  >
    <template #default="{ id: slotId, errorId, hasError }">
      <input
        :id="slotId"
        type="text"
        :name="slotId"
        :value="modelValue"
        autocomplete="off"
        v-bind="attributes"
        :aria-describedby="
          [
            status !== 'none' ? `lookup-status-${id}` : '',
            hasError ? errorId : '',
          ]
            .filter(Boolean)
            .join(' ') || undefined
        "
        :aria-invalid="status === 'invalid' || hasError ? 'true' : undefined"
        @input="handleInput"
        @change="handleChange"
      />
    </template>

    <template #after-input>
      <!-- Lookup Status Indicator -->
      <div
        v-if="status !== 'none'"
        :id="`lookup-status-${id}`"
        class="lookup-status-indicator"
        :class="stateClass"
        role="status"
        aria-live="polite"
      >
        <span
          v-if="statusIconComponent"
          class="lookup-status-icon"
          aria-hidden="true"
        >
          <component
            :is="statusIconComponent"
            :size="16"
            :stroke-width="1.75"
            aria-hidden="true"
            focusable="false"
            class="clinical-icon"
          />
        </span>
        <span class="lookup-status-text">{{ ariaLiveMessage }}</span>
      </div>
      <div
        v-else
        :id="`lookup-status-${id}`"
        class="lookup-status-indicator"
        role="status"
        aria-live="polite"
        style="display: none"
      ></div>
    </template>
  </ClinicalFieldLayout>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { CheckCircle2 } from "../../icons/vectors/circle-check.js";
import { XCircle } from "../../icons/vectors/circle-x.js";
import { Clock } from "../../icons/vectors/clock.js";
import { AlertTriangle } from "../../icons/vectors/triangle-alert.js";
import ClinicalFieldLayout from "./ClinicalFieldLayout.vue";

interface Props {
  // Status message explanation helper
  statusMessage?: string;
  // Active lookup status
  status?: "none" | "loading" | "valid" | "invalid" | "degraded";
  // Field identifier
  id: string;
  // Label for field
  label: string;
  // Active model value
  modelValue?: string | number;
  // Validation error string
  error?: string | null;
  // Grid width span
  gridSpan?: number | string;
  // Query details
  query?: any;
  // Custom element attributes mapping
  attributes?: Record<string, any>;
  // Query permission check
  canManageQueries?: boolean;
  // Formatted query status label
  queryLabel?: string;
}

const props = withDefaults(defineProps<Props>(), {
  statusMessage: "",
  status: "none",
  modelValue: "",
  error: null,
  gridSpan: 12,
  query: null,
  attributes: () => ({}),
  canManageQueries: false,
  queryLabel: "",
});

const emit = defineEmits<{
  (e: "update:modelValue", value: string | number): void;
  (e: "input", value: string | number): void;
  (e: "change", value: string | number, target: HTMLInputElement | null): void;
  (e: "create-query", event: unknown): void;
  (e: "respond-query", event: unknown): void;
  (e: "close-query"): void;
  (e: "reopen-query"): void;
}>();

function handleInput(event: Event) {
  const target = event.target as HTMLInputElement | null;
  const value = target?.value ?? "";
  emit("update:modelValue", value);
  emit("input", value);
}

function handleChange(event: Event) {
  const target = event.target as HTMLInputElement | null;
  emit("change", target?.value ?? "", target);
}

const stateClass = computed(() => {
  if (props.status === "loading") return "lookup-loading";
  if (props.status === "valid") return "lookup-valid";
  if (props.status === "invalid") return "lookup-invalid";
  if (props.status === "degraded") return "lookup-degraded";
  return "";
});

const statusIconComponent = computed(() => {
  if (props.status === "loading") return Clock;
  if (props.status === "valid") return CheckCircle2;
  if (props.status === "invalid") return XCircle;
  if (props.status === "degraded") return AlertTriangle;
  return null;
});

const ariaLiveMessage = computed(() => {
  if (props.statusMessage) return props.statusMessage;
  if (props.status === "loading") return "Searching terminology database...";
  if (props.status === "valid") return "Code is valid.";
  if (props.status === "invalid")
    return "Invalid code. Please check and try again.";
  if (props.status === "degraded")
    return "Terminology service degraded. Validation offline.";
  return "";
});
</script>
