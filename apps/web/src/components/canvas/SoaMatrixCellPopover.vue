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
    :aria-label="`${row.name} at ${col.name} details`"
    popover-class="soa-cell-popover"
    @update:model-value="emit('update:modelValue', $event)"
    @mouseenter="emit('mouseenter')"
    @mouseleave="emit('mouseleave')"
    @focusin="emit('focusin')"
    @focusout="emit('focusout')"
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
</template>

<script setup lang="ts">
import { computed, getCurrentInstance } from "vue";
import type { RouteLocationRaw } from "vue-router";
import { CalendarClock, ExternalLink, MapPin } from "lucide-vue-next";
import { ClinicalPopover } from "ui";
import {
  formatSoaVisitTiming,
  type SoaPopoverColumn,
  type SoaPopoverRow,
  type SoaPopoverVersion,
  type SoaResolvedFootnote,
} from "./soaInspectorContext";

const props = defineProps<{
  popoverId: string;
  modelValue: boolean;
  anchor: HTMLElement | null;
  row: SoaPopoverRow;
  col: SoaPopoverColumn;
  scheduled: boolean;
  activeVersion: SoaPopoverVersion | null;
  footnotes: SoaResolvedFootnote[];
  conductLinkLabel: string;
  newFormLocation?: RouteLocationRaw | null;
}>();

const emit = defineEmits<{
  "update:modelValue": [next: boolean];
  mouseenter: [];
  mouseleave: [];
  focusin: [];
  focusout: [];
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

const visitTiming = computed(() =>
  formatSoaVisitTiming(props.col as Parameters<typeof formatSoaVisitTiming>[0])
);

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
</script>

<style scoped>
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
