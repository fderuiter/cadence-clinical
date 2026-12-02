<template>
  <component
    :is="resolvedIcon"
    :size="normalizedSize"
    :stroke-width="CLINICAL_ICON_STROKE_WIDTH"
    aria-hidden="true"
    focusable="false"
    class="clinical-icon"
  />
</template>

<script setup>
import { computed } from "vue";
import {
  CLINICAL_ICON_STROKE_WIDTH,
  isClinicalRouteIconName,
  isClinicalShellIconName,
  normalizeClinicalIconSize,
  shouldThrowOnUnknownIcon,
} from "../../icons/iconNames.js";
import { getLazyClinicalRouteIcon } from "../../icons/routeIconLoader.js";
import { CLINICAL_SHELL_ICONS } from "../../icons/shellIcons.js";

const props = defineProps({
  name: {
    type: String,
    default: "info",
  },
  size: {
    type: [Number, String],
    default: 16,
  },
});

const resolvedIcon = computed(() => {
  const iconName = props.name ?? "info";
  if (isClinicalShellIconName(iconName)) {
    return CLINICAL_SHELL_ICONS[iconName];
  }
  if (isClinicalRouteIconName(iconName)) {
    return getLazyClinicalRouteIcon(iconName);
  }
  if (shouldThrowOnUnknownIcon()) {
    throw new Error(
      `Unknown ClinicalIcon name "${String(iconName)}". Register a curated vector icon in packages/ui/src/icons/ or pass a valid ClinicalIconName.`
    );
  }
  return CLINICAL_SHELL_ICONS.info;
});

const normalizedSize = computed(() => normalizeClinicalIconSize(props.size));
</script>

<style scoped>
.clinical-icon {
  display: inline-block;
  vertical-align: middle;
  flex-shrink: 0;
}
</style>
