<template>
  <ClinicalPopover
    :id="popoverId"
    :model-value="popoverOpen"
    :anchor="anchor"
    placement="top"
    align="center"
    :preferred-width="288"
    :min-height="80"
    :hover-bridge="true"
    :close-on-escape="true"
    :teleport="true"
    role="region"
    :aria-label="`${row.name} at ${col.name} details`"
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
import type { KernelSoaColumn, KernelSoaRow } from "../../api/kernelApi";

defineProps<{
  popoverId: string;
  popoverOpen: boolean;
  anchor: HTMLElement | null;
  row: KernelSoaRow;
  col: KernelSoaColumn;
}>();

const emit = defineEmits<{
  "update:modelValue": [value: boolean];
  mouseenter: [];
  mouseleave: [];
  focusin: [];
  focusout: [];
}>();
</script>
