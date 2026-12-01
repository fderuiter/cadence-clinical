<template>
  <div class="body-map-widget-container">
    <span class="widget-label">{{ label }}</span>
    <p class="widget-hint">
      Tap the anatomical map, use arrow keys and Enter, or select a region
      button to record symptom location coordinates.
    </p>

    <div
      class="region-presets-grid"
      role="group"
      aria-label="Anatomical region presets"
    >
      <button
        v-for="region in ANATOMICAL_REGIONS"
        :key="region.id"
        type="button"
        class="region-preset-btn"
        :data-testid="`body-region-${region.id}`"
        @click="placeRegionPin(region)"
      >
        {{ region.label }}
      </button>
    </div>

    <div
      class="canvas-wrapper focus-ring-inset"
      role="button"
      tabindex="0"
      :aria-label="`${label} interactive canvas (Cursor ${cursorPos.x.toFixed(1)}%, ${cursorPos.y.toFixed(1)}%)`"
      data-testid="body-map-canvas"
      @click="onCanvasClick"
      @keydown="onCanvasKeydown"
    >
      <div class="anatomical-silhouette" aria-hidden="true">
        <div class="head-region" title="Head / Neck" />
        <div class="torso-region" title="Chest / Abdomen" />
        <div class="limbs-region" title="Arms / Legs" />
      </div>

      <!-- Keyboard target reticle -->
      <div
        class="keyboard-cursor-reticle"
        aria-hidden="true"
        :style="{ left: `${cursorPos.x}%`, top: `${cursorPos.y}%` }"
      />

      <!-- Placed Pin Markers -->
      <div
        v-for="(pin, index) in pins"
        :key="index"
        class="map-pin tabular-nums"
        :style="{ left: `${pin.x}%`, top: `${pin.y}%` }"
        :title="`Location #${index + 1}: (${pin.x.toFixed(1)}%, ${pin.y.toFixed(1)}%)`"
      >
        <span>{{ index + 1 }}</span>
      </div>
    </div>

    <div v-if="pins.length > 0" class="pins-summary">
      <span class="pins-count tabular-nums"
        >{{ pins.length }} location(s) recorded ({{
          pins[pins.length - 1].x.toFixed(1)
        }}%, {{ pins[pins.length - 1].y.toFixed(1) }}%).</span
      >
      <button type="button" class="btn-clear" @click="clearPins">
        Clear Pins
      </button>
    </div>
  </div>
</template>

<script setup>
import { ref, watch } from "vue";
import { usePointerSurface } from "ui";

const ANATOMICAL_REGIONS = [
  { id: "head-neck", label: "Head / Neck", x: 50, y: 14 },
  { id: "chest-abdomen", label: "Chest / Abdomen", x: 50, y: 40 },
  { id: "left-limb", label: "Left Arm", x: 26, y: 42 },
  { id: "right-limb", label: "Right Arm", x: 74, y: 42 },
  { id: "lower-limbs", label: "Arms / Legs", x: 50, y: 76 },
];

const props = defineProps({
  modelValue: { type: Array, default: () => [] },
  label: { type: String, default: "Interactive Body Map" },
});

const emit = defineEmits(["update:modelValue"]);

const pointerSurface = usePointerSurface({
  idleTouchAction: "manipulation",
});

function sanitizePin(pin) {
  const point = pointerSurface.stepPoint2D(
    { x: pin?.x, y: pin?.y },
    { dx: 0, dy: 0 },
    {
      minX: 0,
      maxX: 100,
      minY: 0,
      maxY: 100,
      fallbackX: 50,
      fallbackY: 40,
      precision: 1,
    }
  );
  return pin?.region ? { ...point, region: pin.region } : point;
}

const pins = ref((props.modelValue || []).map(sanitizePin));
const cursorPos = ref({ x: 50, y: 40 });

watch(
  () => props.modelValue,
  (newVal) => {
    pins.value = Array.isArray(newVal) ? newVal.map(sanitizePin) : [];
  }
);

function recordPin(rawX, rawY, region = undefined) {
  const bounded = pointerSurface.stepPoint2D(
    { x: rawX, y: rawY },
    { dx: 0, dy: 0 },
    {
      minX: 0,
      maxX: 100,
      minY: 0,
      maxY: 100,
      fallbackX: cursorPos.value.x,
      fallbackY: cursorPos.value.y,
      precision: 1,
    }
  );
  cursorPos.value = { x: bounded.x, y: bounded.y };
  const entry = region ? { ...bounded, region } : bounded;
  pins.value = [...pins.value, entry];
  emit("update:modelValue", pins.value);
}

const onCanvasClick = (event) => {
  const rect = event?.currentTarget?.getBoundingClientRect?.();
  if (
    rect &&
    rect.width > 0 &&
    rect.height > 0 &&
    typeof event.clientX === "number" &&
    Number.isFinite(event.clientX) &&
    typeof event.clientY === "number" &&
    Number.isFinite(event.clientY)
  ) {
    const x = ((event.clientX - rect.left) / rect.width) * 100;
    const y = ((event.clientY - rect.top) / rect.height) * 100;
    recordPin(x, y);
    return;
  }
  recordPin(cursorPos.value.x, cursorPos.value.y);
};

const onCanvasKeydown = (event) => {
  if (event.key === "Enter" || event.key === " ") {
    event.preventDefault();
    recordPin(cursorPos.value.x, cursorPos.value.y);
    return;
  }
  const delta = pointerSurface.mapArrowKeyToDelta(
    event.key,
    event.shiftKey ? 1 : 5
  );
  if (delta) {
    event.preventDefault();
    cursorPos.value = pointerSurface.stepPoint2D(cursorPos.value, delta, {
      minX: 0,
      maxX: 100,
      minY: 0,
      maxY: 100,
      fallbackX: 50,
      fallbackY: 40,
      precision: 1,
    });
  }
};

const placeRegionPin = (region) => {
  recordPin(region.x, region.y, region.label);
};

const clearPins = () => {
  pins.value = [];
  emit("update:modelValue", []);
};
</script>

<style scoped>
.body-map-widget-container {
  display: flex;
  flex-direction: column;
  gap: var(--spacing-xs, 6px);
  width: 100%;
}

.widget-label {
  font-size: 0.875rem;
  font-weight: 600;
  color: var(--semantic-color-text);
}

.widget-hint {
  font-size: 0.75rem;
  color: var(--semantic-color-text-secondary);
  margin: 0 0 4px 0;
}

.region-presets-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-bottom: 6px;
}

.region-preset-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 44px;
  min-width: 44px;
  padding: 6px 10px;
  border-radius: var(--radius-sm, 6px);
  border: 1px solid var(--semantic-color-border-control);
  background-color: var(--semantic-color-surface);
  color: var(--semantic-color-text);
  font-size: 0.75rem;
  font-weight: 600;
  cursor: pointer;
  box-sizing: border-box;
  touch-action: manipulation;
  transition:
    background-color 0.15s ease,
    border-color 0.15s ease;
}

.region-preset-btn:hover:not(:disabled) {
  background-color: var(--semantic-color-surface-header);
  border-color: var(--semantic-color-primary);
}

.canvas-wrapper {
  position: relative;
  width: 240px;
  max-width: 100%;
  height: 320px;
  border: 2px dashed var(--border);
  border-radius: var(--radius-md, 6px);
  background-color: var(--semantic-color-surface-muted);
  cursor: crosshair;
  margin: 0 auto;
  overflow: hidden;
  touch-action: manipulation;
}

.anatomical-silhouette {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  height: 100%;
  opacity: 0.4;
}

.head-region {
  width: 40px;
  height: 40px;
  border-radius: 50%;
  background-color: var(--semantic-color-text-secondary);
  margin-bottom: 8px;
}

.torso-region {
  width: 70px;
  height: 100px;
  border-radius: 12px;
  background-color: var(--semantic-color-text-secondary);
  margin-bottom: 8px;
}

.limbs-region {
  width: 90px;
  height: 120px;
  border-radius: 8px;
  background-color: var(--semantic-color-text-secondary);
}

.keyboard-cursor-reticle {
  position: absolute;
  width: 14px;
  height: 14px;
  margin-left: -7px;
  margin-top: -7px;
  border: 2px solid var(--semantic-color-primary);
  border-radius: 50%;
  pointer-events: none;
  opacity: 0;
  transition: opacity 0.12s ease;
}

.canvas-wrapper:focus-visible .keyboard-cursor-reticle {
  opacity: 0.9;
}

.map-pin {
  position: absolute;
  width: 20px;
  height: 20px;
  margin-left: -10px;
  margin-top: -10px;
  background-color: var(--error);
  color: var(--semantic-color-surface);
  border-radius: 50%;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: var(--font-size-2xs);
  font-weight: 700;
  box-shadow: var(--shadow-sm);
  pointer-events: none;
}

.pins-summary {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-top: 6px;
  font-size: 0.8125rem;
}

.btn-clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 44px;
  min-width: 44px;
  background: none;
  border: none;
  color: var(--error);
  cursor: pointer;
  text-decoration: underline;
  padding: 4px 8px;
  font-size: 0.8125rem;
  box-sizing: border-box;
}
</style>
