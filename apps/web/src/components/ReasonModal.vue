<template>
  <ClinicalModal
    :id="idPrefix ? idPrefix + 'reason-modal' : 'reason-modal'"
    :is-open="show"
    :teleport="false"
    :show-close="false"
    size="sm"
    dialog-class="modal reason-modal-dialog"
    :title="title"
    :aria-labelledby="idPrefix + 'modal-title'"
    @close="onCancel"
  >
    <p v-if="description">
      {{ description }}
    </p>

    <div class="form-group" style="margin-bottom: 12px">
      <label :for="idPrefix + 'change-reason-select'"
        >Select Standard Reason</label
      >
      <select
        :id="idPrefix + 'change-reason-select'"
        v-model="selectedOption"
        class="reason-control"
        @change="handleSelectChange"
      >
        <option v-for="opt in options" :key="opt.value" :value="opt.value">
          {{ opt.text }}
        </option>
      </select>
    </div>

    <div class="form-group">
      <label :for="idPrefix + 'change-reason-text'"
        >Custom Explanation (Optional)</label
      >
      <textarea
        :id="idPrefix + 'change-reason-text'"
        v-model="customText"
        class="reason-control"
        :placeholder="placeholder"
        :aria-describedby="idPrefix + 'reason-char-count'"
        @input="clearError"
      />
      <div
        :id="idPrefix + 'reason-char-count'"
        class="reason-char-count tabular-nums"
      >
        {{ resolvedLength }} / {{ MINIMUM_REASON_LENGTH }} min characters
      </div>
    </div>

    <!-- Accessible Validation Feedback -->
    <ClinicalLiveRegion
      :id="idPrefix + 'reason-error'"
      variant="banner"
      politeness="assertive"
      tone="error"
      :active="Boolean(validationError)"
      :persist-attributes="false"
      :message="validationError"
      class="validation-error-msg"
      style="margin-top: 8px; font-weight: 600"
    />

    <template #footer>
      <button
        :id="idPrefix + 'btn-cancel-change'"
        class="btn btn-secondary"
        type="button"
        @click="onCancel"
      >
        {{ cancelText }}
      </button>
      <button
        :id="idPrefix + 'btn-save-change'"
        class="btn btn-primary"
        type="button"
        @click="onConfirm"
      >
        {{ confirmText }}
      </button>
    </template>
  </ClinicalModal>
</template>

<script setup>
import { computed, ref, watch } from "vue";
import { ClinicalLiveRegion, ClinicalModal } from "ui";

const MINIMUM_REASON_LENGTH = 10;

const props = defineProps({
  show: {
    type: Boolean,
    required: true,
  },
  title: {
    type: String,
    default: "Reason for Change Required",
  },
  description: {
    type: String,
    default:
      "To comply with 21 CFR Part 11 / EU Annex 11, you must document a reason for this modification.",
  },
  options: {
    type: Array,
    default: () => [
      { value: "Initial Entry", text: "Initial Data Entry" },
      {
        value: "Typographical Error",
        text: "Correction of typographical error",
      },
      { value: "Other", text: "Other (specify below)" },
    ],
  },
  defaultOption: {
    type: String,
    default: "",
  },
  idPrefix: {
    type: String,
    default: "",
  },
  cancelText: {
    type: String,
    default: "Cancel Change",
  },
  confirmText: {
    type: String,
    default: "Sign & Save",
  },
  placeholder: {
    type: String,
    default: "Explain the clinical reason for this modification...",
  },
});

const emit = defineEmits(["confirm", "cancel"]);

const selectedOption = ref("");
const customText = ref("");
const validationError = ref("");

const resolvedReason = computed(() => {
  const sel = selectedOption.value;
  const cust = customText.value.trim();
  if (sel === "Other") {
    return cust;
  }
  return `${sel}${cust ? ": " + cust : ""}`;
});

const resolvedLength = computed(() => resolvedReason.value.trim().length);

// Watch show to reset state on open
watch(
  () => props.show,
  (newVal) => {
    if (newVal) {
      selectedOption.value =
        props.defaultOption || props.options[0]?.value || "";
      customText.value = "";
      validationError.value = "";
    }
  },
  { immediate: true }
);

function handleSelectChange() {
  validationError.value = "";
}

function clearError() {
  validationError.value = "";
}

function onCancel() {
  emit("cancel");
}

function onConfirm() {
  const sel = selectedOption.value;
  const cust = customText.value.trim();

  // Strict non-empty and non-whitespace validation for 'Other'
  if (sel === "Other") {
    if (!cust) {
      validationError.value =
        "Custom explanation is required when selecting 'Other'.";
      return;
    }
  }

  // General check that we actually have a non-empty resolved reason
  const finalReason = resolvedReason.value;
  const trimmed = finalReason.trim();
  if (!trimmed) {
    validationError.value =
      "A non-empty reason for change is strictly required.";
    return;
  }
  if (trimmed.length < MINIMUM_REASON_LENGTH) {
    validationError.value = `Reason for change must be at least ${MINIMUM_REASON_LENGTH} characters (currently ${trimmed.length}).`;
    return;
  }

  emit("confirm", finalReason);
}
</script>

<style scoped>
:deep(.reason-modal-dialog) {
  max-width: 450px;
}

p {
  font-size: 0.9rem;
  color: var(--semantic-color-text-secondary);
  margin: 0 0 12px 0;
}

.form-group {
  min-width: 0;
}

.reason-char-count {
  margin-top: 4px;
  font-size: 0.75rem;
  color: var(--semantic-color-text-secondary);
}

.reason-control {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  padding: 10px;
  border: 1px solid var(--semantic-color-border-control);
  border-radius: 6px;
  font-family: var(--font);
  font-size: 0.9rem;
  background-color: var(--semantic-color-surface);
  color: var(--semantic-color-text);
}

textarea.reason-control {
  height: 80px;
  resize: vertical;
}

.btn {
  max-width: 100%;
  box-sizing: border-box;
}
</style>
