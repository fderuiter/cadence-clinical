<template>
  <ul
    v-if="blockers.length > 0"
    class="readiness-blockers"
    :data-testid="listTestId"
  >
    <li
      v-for="(blocker, bIdx) in blockers"
      :key="`${blocker.kind}-${blocker.target_ref ?? blocker.finding_ref ?? blocker.query_ref ?? bIdx}-${bIdx}`"
      class="readiness-blocker-item"
      :data-blocker-kind="normalizeLockBlockerKind(blocker.kind)"
    >
      <div class="readiness-blocker-main">
        <div class="readiness-blocker-headline">
          <span
            class="clinical-badge blocker-kind-badge"
            :class="getLockBlockerBadgeModifier(blocker.kind)"
            :data-testid="`blocker-kind-${normalizeLockBlockerKind(blocker.kind)}`"
          >
            {{
              formatLockBlockerKindLabel(
                blocker.kind,
                Boolean(blocker.signature_superseded)
              )
            }}
          </span>
          <template v-if="blocker.masked">
            <span class="masked-pill">
              Masked ({{ blocker.mask ?? "Restricted" }})
            </span>
            <strong
              v-if="formatMaskedBlockerOwner(blocker)"
              class="blocker-owner"
            >
              {{ formatMaskedBlockerOwner(blocker) }}:
            </strong>
            <span v-if="blocker.next_action" class="blocker-action">
              {{ blocker.next_action }}
            </span>
          </template>
          <template v-else>
            <strong v-if="blocker.owner" class="blocker-owner">
              {{ blocker.owner }}:
            </strong>
            <span v-if="blocker.subject_code" class="blocker-subject-pill">
              {{ blocker.subject_code }}
            </span>
            <NodeRefChip
              v-for="chip in getLockBlockerChips(blocker)"
              :key="chip.key"
              :node-ref="chip.ref"
              :fallback-title="chip.fallback"
              :to="blockerLocation(blocker)"
              :resolve-remotely="false"
              include-kind
            />
            <span
              v-if="
                blocker.collection_title &&
                blocker.target_kind === 'observation'
              "
              class="blocker-collection"
            >
              {{ blocker.collection_title }}
            </span>
          </template>
        </div>
        <p
          v-if="
            !blocker.masked &&
            (formatLockBlockerDetail(blocker) || blocker.next_action)
          "
          class="readiness-blocker-subline tabular-nums"
        >
          <span v-if="formatLockBlockerDetail(blocker)" class="blocker-detail">
            {{ formatLockBlockerDetail(blocker) }}
          </span>
          <span v-if="blocker.next_action" class="blocker-action">
            <template v-if="formatLockBlockerDetail(blocker)"> — </template
            >{{ blocker.next_action }}
          </span>
        </p>
      </div>
      <div
        v-if="
          !blocker.masked &&
          hasRouter &&
          routerLinkComponent &&
          blockerLocation(blocker)
        "
        class="readiness-blocker-cta"
      >
        <component
          :is="routerLinkComponent"
          class="btn btn-secondary blocker-workspace-link"
          :data-testid="`blocker-open-${indexOffset + bIdx}`"
          :to="blockerLocation(blocker)!"
          @click="onWorkspaceNavigate"
        >
          {{ resolveLockBlockerActionLabel(blocker) }}
        </component>
      </div>
    </li>
  </ul>
</template>

<script setup lang="ts">
import { watch } from "vue";
import type { KernelLockBlocker } from "../../api/kernelApi";
import {
  getLockBlockerBadgeModifier,
  getLockBlockerChips,
  resolveLockBlockerActionLabel,
  resolveLockBlockerLocation,
  seedLockBlockerNodeSummaries,
  useOptionalBlockerRouter,
} from "../../canvas/lockBlockerRoutes";
import {
  formatLockBlockerDetail,
  formatLockBlockerKindLabel,
  formatMaskedBlockerOwner,
  normalizeLockBlockerKind,
} from "../../composables/useSignedKernelLock";
import NodeRefChip from "./NodeRefChip.vue";

const props = withDefaults(
  defineProps<{
    blockers: KernelLockBlocker[];
    studyCode: string;
    listTestId?: string;
    indexOffset?: number;
  }>(),
  {
    listTestId: undefined,
    indexOffset: 0,
  }
);

const emit = defineEmits<{
  (e: "navigate"): void;
}>();

const {
  hasRouter,
  routerLinkComponent,
  handleWorkspaceNavigate: onWorkspaceNavigate,
} = useOptionalBlockerRouter(() => emit("navigate"));

watch(
  () => props.blockers,
  (items) => {
    seedLockBlockerNodeSummaries(items);
  },
  { immediate: true }
);

function blockerLocation(blocker: KernelLockBlocker) {
  return resolveLockBlockerLocation(props.studyCode, blocker);
}
</script>

<style scoped src="./locksSection.css"></style>
<style scoped src="./canvasBanners.css"></style>
