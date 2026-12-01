<script setup>
import { computed, useAttrs, useSlots } from "vue";
import { isClinicalIconName } from "../../icons/iconNames.js";
import ClinicalIcon from "./ClinicalIcon.vue";

defineOptions({
  inheritAttrs: false,
});

const props = defineProps({
  id: {
    type: String,
    default: "",
  },
  regionId: {
    type: String,
    default: "",
  },
  testId: {
    type: String,
    default: "",
  },
  message: {
    type: String,
    default: "",
  },
  politeness: {
    type: String,
    default: "auto",
    validator: (val) => ["auto", "polite", "assertive"].includes(val),
  },
  tone: {
    type: String,
    default: "neutral",
    validator: (val) =>
      ["neutral", "info", "success", "warning", "error"].includes(val),
  },
  variant: {
    type: String,
    default: "strip",
    validator: (val) => ["strip", "banner", "inline", "sr-only"].includes(val),
  },
  active: {
    type: Boolean,
    default: undefined,
  },
  icon: {
    type: [String, Boolean],
    default: undefined,
  },
  persistAttributes: {
    type: Boolean,
    default: true,
  },
  density: {
    type: String,
    default: "compact",
    validator: (val) => ["compact", "touch"].includes(val),
  },
});

const attrs = useAttrs();
const slots = useSlots();

const effectivePoliteness = computed(() => {
  if (props.politeness === "assertive") return "assertive";
  if (props.politeness === "polite") return "polite";
  return props.tone === "error" ? "assertive" : "polite";
});

const normalizedMessage = computed(() =>
  props.message !== null && props.message !== undefined
    ? String(props.message).trim()
    : ""
);

const isActive = computed(() => {
  if (props.active !== undefined) {
    return Boolean(props.active);
  }
  return Boolean(normalizedMessage.value);
});

const isPoliteActive = computed(
  () => isActive.value && effectivePoliteness.value === "polite"
);

const isAssertiveActive = computed(
  () => isActive.value && effectivePoliteness.value === "assertive"
);

const resolvedId = computed(() => props.regionId || props.id || undefined);
const resolvedTestId = computed(() => {
  if (props.testId) return props.testId;
  const rawAttr = attrs["data-testid"];
  return typeof rawAttr === "string" && rawAttr ? rawAttr : undefined;
});

const shouldExposeAttributes = computed(
  () => isActive.value || props.persistAttributes
);

const politeHostId = computed(() =>
  effectivePoliteness.value === "polite" && shouldExposeAttributes.value
    ? resolvedId.value
    : undefined
);

const assertiveHostId = computed(() =>
  effectivePoliteness.value === "assertive" && shouldExposeAttributes.value
    ? resolvedId.value
    : undefined
);

const politeHostTestId = computed(() =>
  effectivePoliteness.value === "polite" && shouldExposeAttributes.value
    ? resolvedTestId.value
    : undefined
);

const assertiveHostTestId = computed(() =>
  effectivePoliteness.value === "assertive" && shouldExposeAttributes.value
    ? resolvedTestId.value
    : undefined
);

const forwardedRootAttrs = computed(() => {
  const next = {};
  for (const [key, value] of Object.entries(attrs)) {
    if (key === "data-testid") continue;
    next[key] = value;
  }
  return next;
});

const DEFAULT_TONE_ICONS = {
  neutral: "info",
  info: "info",
  success: "check-circle",
  warning: "alert-triangle",
  error: "alert-circle",
};

const resolvedIconName = computed(() => {
  if (props.variant === "sr-only" || props.icon === false) {
    return "";
  }
  if (typeof props.icon === "string" && isClinicalIconName(props.icon)) {
    return props.icon;
  }
  if (props.icon === true) {
    return DEFAULT_TONE_ICONS[props.tone] || "info";
  }
  if (props.variant === "inline" && props.icon === undefined) {
    return "";
  }
  return DEFAULT_TONE_ICONS[props.tone] || "info";
});

const hasActionsSlot = computed(() => Boolean(slots.actions));
</script>

<template>
  <div
    v-bind="forwardedRootAttrs"
    :class="[
      'clinical-live-region',
      `clinical-live-region--${variant}`,
      `clinical-live-region--${tone}`,
      `clinical-live-region--${density}`,
      {
        'clinical-live-region--idle': !isActive && variant !== 'sr-only',
        'sr-only': variant === 'sr-only',
      },
    ]"
    data-tabular-nums="true"
  >
    <div
      :id="politeHostId"
      :data-testid="politeHostTestId"
      :class="[
        'clinical-live-region__host',
        { 'sr-only': variant === 'sr-only' || !isPoliteActive },
      ]"
      role="status"
      aria-live="polite"
      aria-atomic="true"
    >
      <ClinicalIcon
        v-if="isPoliteActive && resolvedIconName"
        :name="resolvedIconName"
        :size="16"
        class="clinical-live-region__icon"
      />
      <div v-if="isPoliteActive" class="clinical-live-region__text">
        <slot>{{ normalizedMessage }}</slot>
      </div>
    </div>

    <div
      :id="assertiveHostId"
      :data-testid="assertiveHostTestId"
      :class="[
        'clinical-live-region__host',
        { 'sr-only': variant === 'sr-only' || !isAssertiveActive },
      ]"
      role="alert"
      aria-live="assertive"
      aria-atomic="true"
    >
      <ClinicalIcon
        v-if="isAssertiveActive && resolvedIconName"
        :name="resolvedIconName"
        :size="16"
        class="clinical-live-region__icon"
      />
      <div v-if="isAssertiveActive" class="clinical-live-region__text">
        <slot>{{ normalizedMessage }}</slot>
      </div>
    </div>

    <div
      v-if="isActive && hasActionsSlot && variant !== 'sr-only'"
      class="clinical-live-region__actions"
    >
      <slot name="actions" />
    </div>
  </div>
</template>

<style scoped>
.clinical-live-region {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--spacing-sm);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  line-height: 1.45;
  font-variant-numeric: var(--font-variant-numeric-tabular);
  box-sizing: border-box;
}

.clinical-live-region--idle {
  position: absolute;
  width: 1px;
  height: 1px;
  padding: 0;
  margin: -1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  clip-path: inset(50%);
  white-space: nowrap;
  border: 0;
}

.clinical-live-region--strip {
  padding: var(--spacing-xs) var(--spacing-md);
  border-radius: var(--radius-md);
  border: 1px solid var(--semantic-color-border);
  background-color: var(--semantic-color-surface-subtle);
  color: var(--semantic-color-text);
}

.clinical-live-region--banner {
  padding: var(--spacing-sm) var(--spacing-md);
  border-radius: var(--radius-md);
  border: 1px solid var(--semantic-color-border);
  background-color: var(--semantic-color-surface-subtle);
  color: var(--semantic-color-text);
}

.clinical-live-region--inline {
  padding: 0;
  border: 0;
  background: transparent;
  color: var(--semantic-color-text);
}

.clinical-live-region--touch.clinical-live-region--strip,
.clinical-live-region--touch.clinical-live-region--banner {
  padding: var(--spacing-sm) var(--spacing-md);
}

.clinical-live-region--info.clinical-live-region--strip,
.clinical-live-region--info.clinical-live-region--banner {
  border-color: var(--semantic-color-info-border);
  background-color: var(--semantic-color-info-bg-soft);
  color: var(--semantic-color-text-dark);
}

.clinical-live-region--success.clinical-live-region--strip,
.clinical-live-region--success.clinical-live-region--banner {
  border-color: var(--semantic-color-success-border);
  background-color: var(--semantic-color-success-bg-soft);
  color: var(--semantic-color-success-dark);
}

.clinical-live-region--warning.clinical-live-region--strip,
.clinical-live-region--warning.clinical-live-region--banner {
  border-color: var(--semantic-color-warning-border);
  background-color: var(--semantic-color-warning-bg-soft);
  color: var(--semantic-color-warning-text-dark);
}

.clinical-live-region--error.clinical-live-region--strip,
.clinical-live-region--error.clinical-live-region--banner {
  border-color: var(--semantic-color-error-border);
  background-color: var(--semantic-color-error-bg-soft);
  color: var(--semantic-color-error-text-dark);
}

.clinical-live-region--error.clinical-live-region--inline {
  color: var(--semantic-color-error-text-dark);
}

.clinical-live-region--success.clinical-live-region--inline {
  color: var(--semantic-color-success-dark);
}

.clinical-live-region__host {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--spacing-xs);
  min-width: 0;
  flex: 1 1 auto;
}

.clinical-live-region__icon {
  flex-shrink: 0;
  color: var(--semantic-color-text-secondary);
}

.clinical-live-region--info .clinical-live-region__icon {
  color: var(--semantic-color-info);
}

.clinical-live-region--success .clinical-live-region__icon {
  color: var(--semantic-color-success);
}

.clinical-live-region--warning .clinical-live-region__icon {
  color: var(--semantic-color-warning-dark);
}

.clinical-live-region--error .clinical-live-region__icon {
  color: var(--semantic-color-error-dark);
}

.clinical-live-region__text {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--spacing-xs);
  min-width: 0;
}

.clinical-live-region__actions {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--spacing-xs);
  margin-left: auto;
  flex-shrink: 0;
}
</style>
