<template>
  <ClinicalPopover
    :id="popoverId"
    :model-value="modelValue"
    :anchor="anchor"
    placement="top"
    align="center"
    :preferred-width="288"
    :min-height="80"
    :hover-bridge="true"
    :close-on-escape="true"
    :teleport="true"
    role="region"
    :aria-label="label"
    popover-class="soa-cell-popover"
    @update:model-value="emit('update:modelValue', $event)"
    @mouseenter="emit('mouseenter')"
    @mouseleave="emit('mouseleave')"
    @focusin="emit('focusin')"
    @focusout="emit('focusout')"
  >
    <slot />
  </ClinicalPopover>
</template>

<script setup lang="ts">
import { ClinicalPopover } from "ui";

defineProps<{
  popoverId: string;
  modelValue: boolean;
  anchor: HTMLElement | null;
  label: string;
}>();

const emit = defineEmits<{
  "update:modelValue": [value: boolean];
  mouseenter: [];
  mouseleave: [];
  focusin: [];
  focusout: [];
}>();
</script>
