<template>
  <div
    v-keyboard-click="selectField"
    tabindex="0"
    role="button"
    class="canvas-field-widget"
    :class="{
      'is-selected': isSelected,
      'has-warning': hasWarning,
    }"
    @click="selectField"
    @keydown.enter.prevent="selectField"
    @keydown.space.prevent="selectField"
  >
    <!-- Field Header / Metadata -->
    <div class="field-widget-top">
      <div class="field-widget-info">
        <!-- Drag Handle -->
        <span
          class="field-drag-handle"
          title="Drag to reorder field"
          @click.stop
        >
          ⋮⋮
        </span>
        <!-- Field Reorder Controls -->
        <div class="field-reorder-controls" @click.stop>
          <button
            class="btn-move-up btn-field-move-up"
            :disabled="isFirst"
            title="Move field up"
            aria-label="Move field up"
            @click.stop="$emit('move-field-up')"
          >
            ▲
          </button>
          <button
            class="btn-move-down btn-field-move-down"
            :disabled="isLast"
            title="Move field down"
            aria-label="Move field down"
            @click.stop="$emit('move-field-down')"
          >
            ▼
          </button>
        </div>
        <span class="field-label-text">
          {{ field.label || "Untitled Field" }}
          <span v-if="field.required" class="field-required-star">*</span>
        </span>
      </div>

      <!-- SDTM Tag Badge -->
      <span v-if="field.cdash || field.sdtm" class="sdtm-tag-badge">
        [{{ field.cdash || field.sdtm }}]
      </span>
    </div>

    <!-- Interactive Field Preview -->
    <div class="field-preview-container">
      <template v-if="field.type === 'text'">
        <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
        <input
          type="text"
          disabled
          class="field-preview-input"
          :class="{
            'touch-target-interactive': designerStore.viewport !== 'desktop',
          }"
          placeholder="Text input preview..."
        />
      </template>

      <template v-else-if="field.type === 'numeric'">
        <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
        <input
          type="number"
          disabled
          class="field-preview-input"
          :class="{
            'touch-target-interactive': designerStore.viewport !== 'desktop',
          }"
          placeholder="0.00"
        />
      </template>

      <template v-else-if="field.type === 'date'">
        <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
        <input
          type="date"
          disabled
          class="field-preview-input"
          :class="{
            'touch-target-interactive': designerStore.viewport !== 'desktop',
          }"
        />
      </template>

      <template v-else-if="field.type === 'select'">
        <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
        <select
          disabled
          class="field-preview-input"
          :class="{
            'touch-target-interactive': designerStore.viewport !== 'desktop',
          }"
        >
          <option value="" disabled selected>-- Select Option --</option>
          <option
            v-for="opt in field.options || []"
            :key="opt.value"
            :value="opt.value"
          >
            {{ opt.label }}
          </option>
        </select>
      </template>

      <template v-else-if="field.type === 'radio'">
        <div class="crf-w-1">
          <label
            v-for="opt in field.options || [
              { value: 'Y', label: 'Yes' },
              { value: 'N', label: 'No' },
            ]"
            :key="opt.value"
            :class="{ 'touch-target': designerStore.viewport !== 'desktop' }"
            class="crf-w-2"
          >
            <input
              type="radio"
              disabled
              :class="{
                'touch-target-interactive':
                  designerStore.viewport !== 'desktop',
              }"
              class="crf-w-3"
            />
            <span>{{ opt.label }}</span>
          </label>
        </div>
      </template>

      <template v-else-if="field.type === 'grid'">
        <div class="crf-w-4">
          <table class="crf-w-5">
            <thead>
              <tr class="crf-w-6">
                <th class="crf-w-7">Column 1</th>
                <th class="crf-w-8">Column 2</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td class="crf-w-9">Data item A</td>
                <td class="crf-w-10">Data item B</td>
              </tr>
            </tbody>
          </table>
        </div>
      </template>

      <template
        v-else-if="field.type === 'file' || field.type === 'file upload'"
      >
        <div class="crf-w-11">
          <span> Attachment Upload Area</span>
        </div>
      </template>

      <template v-else>
        <div class="crf-w-12">Standard clinical field preview</div>
      </template>
    </div>

    <!-- Selected Actions Toolbar -->
    <div v-if="isSelected" class="widget-actions crf-w-13">
      <button
        title="Duplicate Field"
        @click.stop="$emit('duplicate-field', field.id)"
        class="crf-w-14"
      >
        Duplicate
      </button>
      <span class="crf-w-15">|</span>
      <button
        title="Inspect Properties"
        @click.stop="$emit('select-field', field.id)"
        class="crf-w-14"
      >
        Inspect
      </button>
      <span class="crf-w-15">|</span>
      <button
        title="Delete Field"
        @click.stop="$emit('delete-field', field.id)"
        class="crf-w-16"
      >
        Delete
      </button>
    </div>

    <!-- Layout Warning Banner -->
    <div v-if="hasWarning" class="crf-w-17">
      <span><ClinicalIcon name="alert-triangle" :size="16" /></span>
      <span class="crf-w-18">{{ warningMessage }}</span>
    </div>
  </div>
</template>

<script setup>
import { ClinicalIcon } from "ui/components";
/**
 * CanvasFieldWidget component
 *
 * Represents an individual interactive field widget on the eCRF designer canvas.
 * Handles selection, duplication, deletion, property inspection, and live responsive width alerts.
 */
import { computed } from "vue";
import { useDesignerStore } from "../../stores/designer.js";
import { vKeyboardClick } from "../../directives/keyboardClick.js";

const designerStore = useDesignerStore();

const props = defineProps({
  field: {
    type: Object,
    required: true,
  },
  selectedFieldId: {
    type: String,
    default: null,
  },
  hasWarning: {
    type: Boolean,
    default: false,
  },
  warningMessage: {
    type: String,
    default: "",
  },
  fieldIndex: {
    type: Number,
    default: 0,
  },
  totalFields: {
    type: Number,
    default: 1,
  },
  isFirst: {
    type: Boolean,
    default: false,
  },
  isLast: {
    type: Boolean,
    default: false,
  },
});

const emit = defineEmits([
  "select-field",
  "duplicate-field",
  "delete-field",
  "move-field-up",
  "move-field-down",
]);

const isSelected = computed(() => {
  return props.selectedFieldId === props.field.id;
});

function selectField() {
  emit("select-field", props.field.id);
}
</script>

<style scoped>
@import "./canvasFieldWidget.css";

.canvas-field-widget {
  min-height: 100px;
  padding: 12px 14px;
  border-radius: 8px;
  border: 2px solid var(--semantic-color-border);
  background-color: var(--semantic-color-surface);
  transition:
    background-color 0.15s ease,
    border-color 0.15s ease;
  margin-bottom: 8px;
  cursor: pointer;
}

.canvas-field-widget:hover {
  border-color: var(--semantic-color-divider-accent);
  box-shadow: var(--shadow-sm);
}

.canvas-field-widget.is-selected {
  border-color: var(--semantic-color-primary);
  box-shadow: var(--shadow-focus-ring);
}

.field-widget-top {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 6px;
}

.field-widget-info {
  display: flex;
  align-items: center;
  gap: 8px;
}

.field-drag-handle {
  cursor: grab;
  color: var(--semantic-color-text-secondary);
  font-size: 1.1rem;
  touch-action: none;
  user-select: none;
}

.field-label-text {
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--semantic-color-text-dark);
}

.field-required-star {
  color: var(--semantic-color-error);
  font-weight: bold;
}

.sdtm-tag-badge {
  font-family: var(--semantic-font-mono);
  font-size: var(--font-size-2xs);
  font-weight: 700;
  color: var(--semantic-color-primary);
  background-color: var(--semantic-color-primary-light);
  border: 1px solid var(--semantic-color-info-border);
  padding: 2px 6px;
  border-radius: 4px;
}

.field-reorder-controls {
  display: inline-flex;
  align-items: center;
  gap: 2px;
}

.field-preview-container {
  margin-top: 6px;
  pointer-events: none;
}

.field-preview-input {
  width: 100%;
  border: 1px solid var(--semantic-color-border-control);
  border-radius: 6px;
  padding: 8px 10px;
  font-size: 0.82rem;
  background-color: var(--semantic-color-surface-muted);
  color: var(--semantic-color-text-secondary);
  cursor: pointer;
  box-sizing: border-box;
  pointer-events: none;
}
</style>

<style scoped src="./crfReorderControls.css"></style>
