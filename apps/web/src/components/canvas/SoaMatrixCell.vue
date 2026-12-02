<template>
  <td
    class="soa-cell"
    :class="{
      'soa-cell--scheduled': scheduled,
      'soa-cell--selected': selected,
    }"
  >
    <div ref="anchorWrapRef" class="soa-cell-actions">
      <button
        :id="`soa-cell-${row.collection_spec_id}-${col.activity_id}`"
        type="button"
        class="soa-cell-btn"
        :class="{
          'is-scheduled': scheduled,
          'is-selected': selected,
        }"
        :data-row="rowIdx"
        :data-col="colIdx"
        :tabindex="tabindex"
        :aria-pressed="selected"
        :aria-describedby="popoverOpen ? popoverId : undefined"
        :aria-label="cellLabel"
        @mouseenter="onTriggerMouseEnter"
        @mouseleave="onTriggerMouseLeave"
        @focusin="onTriggerFocusIn"
        @focusout="onTriggerFocusOut"
        @focus="emit('cellFocus', rowIdx, colIdx, row, col)"
        @keydown="emit('cellKeydown', $event, rowIdx, colIdx)"
        @click="emit('cellClick', row, col)"
      >
        <Check v-if="scheduled" :size="16" aria-hidden="true" />
        <Minus v-else :size="14" class="soa-cell-dash" aria-hidden="true" />
      </button>

      <component
        :is="linkTag"
        v-if="scheduled && newFormLocation"
        :id="`soa-cell-conduct-${row.collection_spec_id}-${col.activity_id}`"
        data-testid="soa-cell-conduct-link"
        class="soa-cell-conduct-link"
        v-bind="conductLinkProps"
        :aria-label="conductLinkLabel"
        :title="conductLinkLabel"
        @mouseenter="onTriggerMouseEnter"
        @mouseleave="onTriggerMouseLeave"
        @focusin="onTriggerFocusIn"
        @focusout="onTriggerFocusOut"
      >
        <ExternalLink :size="13" :stroke-width="1.75" aria-hidden="true" />
        <span class="sr-only">{{ conductLinkLabel }}</span>
      </component>
    </div>

    <SoaMatrixCellPopover
      v-if="popoverOpen"
      :popover-id="popoverId"
      :model-value="popoverOpen"
      :anchor="anchorWrapRef"
      :row="row"
      :col="col"
      :scheduled="scheduled"
      :active-version="activeVersion"
      :footnotes="footnotes"
      :conduct-link-label="conductLinkLabel"
      :new-form-location="newFormLocation"
      @update:model-value="onPopoverModelUpdate"
      @mouseenter="onPopoverMouseEnter"
      @mouseleave="onPopoverMouseLeave"
      @focusin="onPopoverFocusIn"
      @focusout="onPopoverFocusOut"
    />
  </td>
</template>

<script setup lang="ts">
import { computed, getCurrentInstance, onBeforeUnmount, ref } from "vue";
import type { RouteLocationRaw } from "vue-router";
import { Check, ExternalLink, Minus } from "lucide-vue-next";
import type {
  KernelProtocolVersion,
  KernelSoaColumn,
  KernelSoaRow,
} from "../../api/kernelApi";
import { defineLazyOverlay } from "../../utils/lazyOverlay";
import type { SoaResolvedFootnote } from "./soaInspectorContext";

const SoaMatrixCellPopover = defineLazyOverlay(
  () => import("./SoaMatrixCellPopover.vue")
);

const props = defineProps<{
  row: KernelSoaRow;
  col: KernelSoaColumn;
  rowIdx: number;
  colIdx: number;
  scheduled: boolean;
  selected: boolean;
  tabindex: number;
  cellLabel: string;
  activeVersion: KernelProtocolVersion | null;
  footnotes: SoaResolvedFootnote[];
  participantLabel?: string | null;
  newFormLocation?: RouteLocationRaw | null;
}>();

const emit = defineEmits<{
  cellFocus: [
    rowIdx: number,
    colIdx: number,
    row: KernelSoaRow,
    col: KernelSoaColumn,
  ];
  cellKeydown: [event: KeyboardEvent, rowIdx: number, colIdx: number];
  cellClick: [row: KernelSoaRow, col: KernelSoaColumn];
}>();

const instance = getCurrentInstance();
const routerLinkComponent = instance?.appContext.components.RouterLink ?? null;
const linkTag = computed(() => routerLinkComponent ?? "a");

const conductLinkProps = computed(() => {
  if (!props.newFormLocation) return {};
  if (routerLinkComponent) {
    return { to: props.newFormLocation };
  }
  return {
    href:
      typeof props.newFormLocation === "string" ? props.newFormLocation : "#",
  };
});

const conductLinkLabel = computed(() =>
  props.participantLabel
    ? `Open new ${props.col.name} form for ${props.participantLabel}`
    : `Open new ${props.col.name} form in Conduct`
);

const popoverId = computed(() =>
  `soa-popover-${props.row.collection_spec_id}-${props.col.activity_id}`.replace(
    /[^a-zA-Z0-9_-]/g,
    "-"
  )
);

const anchorWrapRef = ref<HTMLElement | null>(null);
const pointerInsideTrigger = ref(false);
const pointerInsidePopover = ref(false);
const focusInsideTrigger = ref(false);
const focusInsidePopover = ref(false);
const dismissedByEscape = ref(false);
const popoverOpen = ref(false);
let closeTimer: ReturnType<typeof setTimeout> | null = null;

function clearCloseTimer() {
  if (closeTimer !== null) {
    clearTimeout(closeTimer);
    closeTimer = null;
  }
}

function syncOpenSoon() {
  clearCloseTimer();
  if (
    !dismissedByEscape.value &&
    (pointerInsideTrigger.value ||
      pointerInsidePopover.value ||
      focusInsideTrigger.value ||
      focusInsidePopover.value)
  ) {
    popoverOpen.value = true;
    return;
  }
  closeTimer = setTimeout(() => {
    if (
      !pointerInsideTrigger.value &&
      !pointerInsidePopover.value &&
      !focusInsideTrigger.value &&
      !focusInsidePopover.value
    ) {
      popoverOpen.value = false;
    }
  }, 110);
}

function onTriggerMouseEnter() {
  dismissedByEscape.value = false;
  pointerInsideTrigger.value = true;
  syncOpenSoon();
}

function onTriggerMouseLeave() {
  pointerInsideTrigger.value = false;
  syncOpenSoon();
}

function onTriggerFocusIn() {
  dismissedByEscape.value = false;
  focusInsideTrigger.value = true;
  syncOpenSoon();
}

function onTriggerFocusOut(event: FocusEvent) {
  const next = event.relatedTarget as Node | null;
  if (next && anchorWrapRef.value?.contains(next)) return;
  focusInsideTrigger.value = false;
  syncOpenSoon();
}

function onPopoverMouseEnter() {
  pointerInsidePopover.value = true;
  syncOpenSoon();
}

function onPopoverMouseLeave() {
  pointerInsidePopover.value = false;
  syncOpenSoon();
}

function onPopoverFocusIn() {
  focusInsidePopover.value = true;
  syncOpenSoon();
}

function onPopoverFocusOut() {
  focusInsidePopover.value = false;
  syncOpenSoon();
}

function onPopoverModelUpdate(next: boolean) {
  if (!next) {
    dismissedByEscape.value = true;
    popoverOpen.value = false;
  }
}

onBeforeUnmount(() => {
  clearCloseTimer();
});
</script>

<style scoped>
.soa-cell {
  text-align: center;
  padding: 2px 4px;
  border-bottom: 1px solid var(--border);
  border-right: 1px solid var(--border);
  vertical-align: middle;
}

.soa-cell--scheduled {
  background: var(--semantic-color-success-bg-soft);
}

.soa-cell--selected {
  box-shadow: inset 0 0 0 2px
    var(--accent, var(--semantic-color-interactive-primary));
}

.soa-cell-actions {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 2px;
}

.soa-cell-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 44px;
  min-height: 44px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: inherit;
  cursor: pointer;
}

.soa-cell-btn.is-scheduled {
  color: var(--semantic-color-success);
}

.soa-cell-btn.is-selected {
  border-color: var(--accent, var(--semantic-color-interactive-primary));
  background: var(--semantic-color-surface);
}

.soa-cell-dash {
  opacity: 0.45;
}

.soa-cell-conduct-link {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 32px;
  min-height: 32px;
  padding: 4px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--semantic-color-surface);
  color: var(--accent, var(--semantic-color-interactive-primary));
  text-decoration: none;
}
</style>
