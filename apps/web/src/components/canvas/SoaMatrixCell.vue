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

    <ClinicalPopover
      v-if="popoverOpen"
      :id="popoverId"
      :model-value="popoverOpen"
      :anchor="anchorWrapRef"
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
      @update:model-value="onPopoverModelUpdate"
      @mouseenter="onPopoverMouseEnter"
      @mouseleave="onPopoverMouseLeave"
      @focusin="onPopoverFocusIn"
      @focusout="onPopoverFocusOut"
    >
      <div class="soa-popover-body" data-testid="soa-cell-popover">
        <div class="soa-popover-header">
          <strong class="soa-popover-title">
            {{ row.name }} · {{ col.name }}
          </strong>
          <span v-if="versionBadge" class="soa-popover-badge">
            {{ versionBadge }}
          </span>
        </div>

        <div class="soa-popover-meta numeric">
          <span>
            <CalendarClock :size="13" :stroke-width="1.75" aria-hidden="true" />
            Window: {{ visitTiming }}
          </span>
          <span v-if="col.locations?.length">
            <MapPin :size="13" :stroke-width="1.75" aria-hidden="true" />
            {{ col.locations.join(", ") }}
          </span>
        </div>

        <div class="soa-popover-status">
          <span>{{ scheduled ? "Scheduled" : "Not scheduled" }}</span>
          <span>·</span>
          <span>{{ governanceLabel }}</span>
        </div>

        <ul v-if="footnotes.length" class="soa-popover-footnotes">
          <li v-for="fn in footnotes" :key="fn.number">
            <strong class="numeric">Footnote [{{ fn.number }}]:</strong>
            {{ fn.text }}
          </li>
        </ul>

        <component
          :is="linkTag"
          v-if="scheduled && newFormLocation"
          data-testid="soa-popover-conduct-link"
          class="soa-popover-conduct-link"
          v-bind="conductLinkProps"
        >
          <ExternalLink :size="14" :stroke-width="1.75" aria-hidden="true" />
          <span>{{ conductLinkLabel }}</span>
        </component>
      </div>
    </ClinicalPopover>
  </td>
</template>

<script setup lang="ts">
import { computed, getCurrentInstance, onBeforeUnmount, ref } from "vue";
import type { RouteLocationRaw } from "vue-router";
import {
  CalendarClock,
  Check,
  ExternalLink,
  MapPin,
  Minus,
} from "lucide-vue-next";
import type {
  KernelProtocolVersion,
  KernelSoaColumn,
  KernelSoaRow,
} from "../../api/kernelApi";
import { defineLazyOverlay } from "../../utils/lazyOverlay";
import {
  formatSoaVisitTiming,
  type SoaResolvedFootnote,
} from "./soaInspectorContext";

const ClinicalPopover = defineLazyOverlay(
  () => import("./LazyClinicalPopover.js")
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

const visitTiming = computed(() => formatSoaVisitTiming(props.col));

const versionBadge = computed(() => {
  if (!props.activeVersion) return "";
  return `V${props.activeVersion.number} ${String(props.activeVersion.status).toUpperCase()}`;
});

const governanceLabel = computed(() => {
  const isApproved =
    String(props.activeVersion?.status ?? "").toLowerCase() === "approved" &&
    Boolean(props.row.protocol_element || props.col.protocol_element);
  return isApproved ? "Governed" : "Draft preview";
});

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

.soa-popover-body {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px 14px;
  border-radius: 8px;
  border: 1px solid var(--border-control, var(--border));
  background: var(--color-surface, var(--semantic-color-surface));
  box-shadow: var(--shadow-lg);
  font-size: 0.8125rem;
  color: var(--semantic-color-text-body, var(--color-text));
}

.soa-popover-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 8px;
}

.soa-popover-title {
  font-size: 0.84rem;
  line-height: 1.3;
}

.soa-popover-badge {
  flex: none;
  padding: 1px 6px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--neutral-light);
  font-family: var(--semantic-font-mono);
  font-size: 0.75rem;
  font-weight: 600;
}

.soa-popover-meta {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  color: var(--neutral-dark);
  font-variant-numeric: tabular-nums;
}

.soa-popover-meta span {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.soa-popover-status {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 0.75rem;
  font-weight: 600;
  color: var(--neutral-dark);
}

.soa-popover-footnotes {
  margin: 2px 0 0;
  padding: 6px 8px;
  list-style: none;
  border-radius: 6px;
  background: var(--neutral-light);
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 0.76rem;
}

.soa-popover-conduct-link {
  margin-top: 2px;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 28px;
  padding: 4px 8px;
  border-radius: 6px;
  border: 1px solid var(--accent, var(--semantic-color-interactive-primary));
  color: var(--accent, var(--semantic-color-interactive-primary));
  font-weight: 600;
  text-decoration: none;
}

.numeric {
  font-variant-numeric: tabular-nums;
}
</style>
