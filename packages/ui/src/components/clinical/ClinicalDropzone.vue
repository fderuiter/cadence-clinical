<script setup>
import { computed, nextTick, onBeforeUnmount, ref, useId, watch } from "vue";
import { handoffFocus } from "../../composables/useInlineFocusHandoff.js";
import { isClinicalIconName } from "../../icons/iconNames.js";
import ClinicalIcon from "./ClinicalIcon.vue";

const props = defineProps({
  inputId: {
    type: String,
    default: "",
  },
  accept: {
    type: String,
    default: "",
  },
  multiple: {
    type: Boolean,
    default: false,
  },
  disabled: {
    type: Boolean,
    default: false,
  },
  hasSelection: {
    type: Boolean,
    default: false,
  },
  icon: {
    type: String,
    default: "",
  },
  promptText: {
    type: String,
    default: "",
  },
  hintText: {
    type: String,
    default: "",
  },
  buttonLabel: {
    type: String,
    default: "Browse files",
  },
  buttonContext: {
    type: String,
    default: "",
  },
  buttonClass: {
    type: String,
    default: "",
  },
  inputAriaLabel: {
    type: String,
    default: "",
  },
  describedBy: {
    type: String,
    default: "",
  },
  removable: {
    type: Boolean,
    default: false,
  },
  removeLabel: {
    type: String,
    default: "Remove file",
  },
  removeContext: {
    type: String,
    default: "",
  },
  removeButtonClass: {
    type: String,
    default: "",
  },
});

const emit = defineEmits([
  "files-selected",
  "file-selected",
  "change",
  "remove",
]);

const fallbackUid = useId();
const dropzoneRef = ref(null);
const fileInputRef = ref(null);
const browseButtonRef = ref(null);
const isDragging = ref(false);
const lastSelectionSummary = ref("");
const removedAnnouncement = ref("");

const resolvedInputId = computed(
  () => props.inputId || `clinical-dropzone-input-${fallbackUid}`
);

function recordSelectedFilesSummary(files) {
  removedAnnouncement.value = "";
  if (!Array.isArray(files) || files.length === 0) return;
  const nextSummary =
    files.length === 1
      ? files[0]?.name
        ? `Selected file: ${files[0].name}`
        : "File selected."
      : `Selected ${files.length} files.`;
  if (lastSelectionSummary.value === nextSummary) {
    lastSelectionSummary.value = "";
    void nextTick(() => {
      lastSelectionSummary.value = nextSummary;
    });
    return;
  }
  lastSelectionSummary.value = nextSummary;
}

watch(
  () => props.hasSelection,
  (selected, prevSelected) => {
    if (selected) {
      removedAnnouncement.value = "";
      if (!lastSelectionSummary.value) {
        lastSelectionSummary.value = "File selected.";
      }
    } else if (prevSelected) {
      lastSelectionSummary.value = "";
      removedAnnouncement.value = "Selected file removed.";
    }
  }
);

const openFilePicker = () => {
  if (props.disabled) return;
  fileInputRef.value?.click();
};

const resetInput = () => {
  if (fileInputRef.value) {
    fileInputRef.value.value = "";
  }
};

const emitFiles = (fileList) => {
  const files = fileList ? Array.from(fileList) : [];
  if (files.length === 0) return;
  recordSelectedFilesSummary(files);
  emit("files-selected", files);
  emit("file-selected", files[0]);
};

const onInputChange = (event) => {
  const files = event.target?.files ? Array.from(event.target.files) : [];
  if (event.target && "value" in event.target) {
    try {
      event.target.value = "";
    } catch {
      // Ignore synthetic event targets with read-only value descriptors
    }
  }
  emit("change", event);
  if (files.length > 0) {
    recordSelectedFilesSummary(files);
    emit("files-selected", files);
    emit("file-selected", files[0]);
  }
};

const onDragEnter = (event) => {
  event?.preventDefault?.();
  if (props.disabled) return;
  isDragging.value = true;
};

const onDragOver = (event) => {
  event?.preventDefault?.();
  if (props.disabled) return;
  isDragging.value = true;
};

const onDragLeave = (event) => {
  event?.preventDefault?.();
  isDragging.value = false;
};

const onDrop = (event) => {
  event?.preventDefault?.();
  isDragging.value = false;
  if (props.disabled) return;
  emitFiles(event?.dataTransfer?.files);
};

const detachDragListeners = (el) => {
  if (!el?.removeEventListener) return;
  el.removeEventListener("dragenter", onDragEnter);
  el.removeEventListener("dragover", onDragOver);
  el.removeEventListener("dragleave", onDragLeave);
  el.removeEventListener("drop", onDrop);
};

watch(
  dropzoneRef,
  (el, prevEl) => {
    detachDragListeners(prevEl);
    if (!el?.addEventListener) return;
    el.addEventListener("dragenter", onDragEnter);
    el.addEventListener("dragover", onDragOver);
    el.addEventListener("dragleave", onDragLeave);
    el.addEventListener("drop", onDrop);
  },
  { immediate: true }
);

onBeforeUnmount(() => {
  detachDragListeners(dropzoneRef.value);
});

const onRemove = () => {
  if (props.disabled) return;
  resetInput();
  lastSelectionSummary.value = "";
  removedAnnouncement.value = "Selected file removed.";
  emit("remove");
  void handoffFocus(
    [
      browseButtonRef,
      ".clinical-dropzone-browse-btn",
      "button:not([disabled])",
    ],
    {
      container: dropzoneRef,
      includeDefaultFallbacks: false,
    }
  );
};

defineExpose({
  openFilePicker,
  resetInput,
  fileInputRef,
  browseButtonRef,
});
</script>

<template>
  <div
    ref="dropzoneRef"
    class="clinical-dropzone"
    :class="{
      'is-dragging': isDragging,
      'has-file': hasSelection,
      'is-disabled': disabled,
    }"
  >
    <input
      :id="resolvedInputId"
      ref="fileInputRef"
      type="file"
      class="clinical-dropzone-input"
      tabindex="-1"
      :accept="accept || undefined"
      :multiple="multiple"
      :disabled="disabled"
      :aria-label="inputAriaLabel || buttonLabel"
      @change="onInputChange"
    />

    <div class="clinical-dropzone-body">
      <span
        v-if="$slots.icon || icon"
        class="clinical-dropzone-icon"
        aria-hidden="true"
      >
        <slot name="icon">
          <ClinicalIcon
            v-if="isClinicalIconName(icon)"
            :name="icon"
            :size="20"
          />
          <template v-else>{{ icon }}</template>
        </slot>
      </span>

      <div v-if="$slots.prompt || promptText" class="clinical-dropzone-prompt">
        <slot name="prompt">
          <p class="clinical-dropzone-title">{{ promptText }}</p>
        </slot>
      </div>

      <p v-if="$slots.hint || hintText" class="clinical-dropzone-hint">
        <slot name="hint">{{ hintText }}</slot>
      </p>

      <div
        class="clinical-dropzone-selected"
        :class="{ 'sr-only': !(hasSelection && $slots.selected) }"
        role="status"
        aria-live="polite"
        aria-atomic="true"
      >
        <slot v-if="hasSelection && $slots.selected" name="selected" />
        <span v-else-if="hasSelection || lastSelectionSummary">{{
          lastSelectionSummary || "File selected."
        }}</span>
        <span v-else-if="removedAnnouncement">{{ removedAnnouncement }}</span>
      </div>

      <div class="clinical-dropzone-actions">
        <button
          ref="browseButtonRef"
          type="button"
          :class="buttonClass || 'clinical-dropzone-browse-btn'"
          :disabled="disabled"
          :aria-describedby="describedBy || undefined"
          @click="openFilePicker"
        >
          {{ buttonLabel
          }}<span v-if="buttonContext" class="sr-only">
            {{ buttonContext }}</span
          >
        </button>

        <button
          v-if="removable && hasSelection"
          type="button"
          :class="removeButtonClass || 'clinical-dropzone-remove-btn'"
          :disabled="disabled"
          @click="onRemove"
        >
          {{ removeLabel
          }}<span v-if="removeContext" class="sr-only">
            {{ removeContext }}</span
          >
        </button>

        <slot
          name="actions"
          :open-file-picker="openFilePicker"
          :reset-input="resetInput"
        />
      </div>
    </div>
  </div>
</template>

<style scoped>
.clinical-dropzone {
  border: 2px dashed var(--semantic-color-border-control);
  border-radius: var(--radius-md);
  padding: var(--spacing-lg);
  text-align: center;
  background-color: var(--semantic-color-surface-muted);
  transition:
    border-color 0.15s ease,
    background-color 0.15s ease;
}

.clinical-dropzone.is-dragging {
  border-color: var(--semantic-color-primary);
  background-color: var(--semantic-color-primary-light);
}

.clinical-dropzone.has-file {
  border-style: solid;
  border-color: var(--semantic-color-success);
  background-color: var(--semantic-color-success-bg-soft);
}

.clinical-dropzone.is-disabled {
  opacity: 0.6;
}

.clinical-dropzone-input {
  display: none;
}

.clinical-dropzone-body {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--spacing-xs);
}

.clinical-dropzone-icon {
  font-size: var(--font-size-2xl);
  line-height: 1.1;
}

.clinical-dropzone-title {
  margin: 0;
  font-size: var(--font-size-sm);
  font-weight: 600;
  color: var(--semantic-color-text);
}

.clinical-dropzone-hint {
  margin: 0;
  font-size: var(--font-size-xs);
  color: var(--semantic-color-text-muted);
}

.clinical-dropzone-selected {
  width: 100%;
  margin-top: var(--spacing-2xs);
  color: var(--semantic-color-text);
}

.clinical-dropzone-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: center;
  gap: var(--spacing-xs);
  margin-top: var(--spacing-2xs);
}

.clinical-dropzone-browse-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 36px;
  padding: var(--spacing-xs) var(--spacing-md);
  border-radius: var(--radius-sm);
  border: 1px solid var(--semantic-color-primary-dark);
  background-color: var(--semantic-color-surface);
  color: var(--semantic-color-primary-dark);
  font-family: var(--font-sans);
  font-size: var(--font-size-xs);
  font-weight: 600;
  cursor: pointer;
}

.clinical-dropzone-browse-btn:hover:not(:disabled) {
  background-color: var(--semantic-color-primary-light);
}

.clinical-dropzone-remove-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 36px;
  padding: var(--spacing-xs) var(--spacing-sm);
  border-radius: var(--radius-sm);
  border: 1px solid var(--semantic-color-error-border);
  background-color: var(--semantic-color-surface);
  color: var(--semantic-color-error-dark);
  font-family: var(--font-sans);
  font-size: var(--font-size-xs);
  font-weight: 600;
  cursor: pointer;
}

.clinical-dropzone-remove-btn:hover:not(:disabled) {
  background-color: var(--semantic-color-error-bg-soft);
}

.clinical-dropzone-browse-btn:disabled,
.clinical-dropzone-remove-btn:disabled {
  cursor: not-allowed;
  opacity: 0.6;
}

@media (prefers-reduced-motion: reduce) {
  .clinical-dropzone {
    transition: none;
  }
}
</style>
