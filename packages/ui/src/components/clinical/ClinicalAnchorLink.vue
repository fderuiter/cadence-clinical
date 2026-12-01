<script setup>
import { computed } from "vue";
import { handoffFocus } from "../../composables/useInlineFocusHandoff.js";

const props = defineProps({
  href: {
    type: String,
    required: true,
  },
  scrollIfOffscreen: {
    type: Boolean,
    default: true,
  },
  fallbackTargets: {
    type: Array,
    default: () => [],
  },
});

const emit = defineEmits(["activate"]);

const resolvedHref = computed(() => {
  const raw = typeof props.href === "string" ? props.href.trim() : "";
  if (!raw) return "#";
  if (raw.includes("#")) return raw;
  return `#${raw}`;
});

function extractTargetId(hrefValue) {
  const hashIndex = hrefValue.indexOf("#");
  if (hashIndex < 0) return "";
  const rawFragment = hrefValue.slice(hashIndex + 1).trim();
  if (!rawFragment) return "";
  try {
    return decodeURIComponent(rawFragment);
  } catch {
    return rawFragment;
  }
}

function isModifiedActivation(event) {
  return Boolean(
    event.metaKey ||
    event.ctrlKey ||
    event.shiftKey ||
    event.altKey ||
    (typeof event.button === "number" && event.button !== 0)
  );
}

function handleClick(event) {
  if (!event || event.defaultPrevented || isModifiedActivation(event)) {
    return;
  }

  const targetId = extractTargetId(resolvedHref.value);
  if (!targetId) {
    event.preventDefault();
    return;
  }

  event.preventDefault();
  emit("activate", {
    targetId,
    href: resolvedHref.value,
    event,
  });

  const extraFallbacks = Array.isArray(props.fallbackTargets)
    ? props.fallbackTargets
    : [];

  void handoffFocus(
    [
      () =>
        typeof document !== "undefined"
          ? document.getElementById(targetId)
          : null,
      ...extraFallbacks,
    ],
    {
      scrollIfOffscreen: props.scrollIfOffscreen,
    }
  );
}
</script>

<template>
  <a :href="resolvedHref" @click="handleClick">
    <slot />
  </a>
</template>
