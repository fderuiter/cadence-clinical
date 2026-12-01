<template>
  <section
    v-if="readinessLoading || readiness"
    class="readiness-overview-card"
    data-testid="locks-closeout-readiness-card"
    aria-labelledby="locks-closeout-readiness-heading"
  >
    <header class="readiness-overview-header">
      <div class="readiness-overview-titles">
        <h3 id="locks-closeout-readiness-heading">
          Closeout readiness (visible to all study roles)
        </h3>
        <p class="apply-card-subtitle">
          Role-scoped gating assertions required prior to irreversible database
          lock
        </p>
      </div>
      <div
        v-if="
          readiness && !readiness.ready_for_lock && resolvedBlockerCount > 0
        "
        class="readiness-role-filters"
        :data-testid="
          activeGovernanceSheet === 'blockers'
            ? 'card-locks-blocker-filters'
            : 'study-locks-blocker-filters'
        "
        role="group"
        aria-label="Filter closeout blockers by role"
      >
        <button
          v-for="opt in LOCK_BLOCKER_ROLE_FILTERS"
          :key="opt.id"
          type="button"
          class="readiness-filter-pill tabular-nums"
          :class="{
            'readiness-filter-pill--active': selectedRoleFilter === opt.id,
          }"
          :data-testid="
            activeGovernanceSheet === 'blockers'
              ? `card-blocker-role-filter-${opt.id}`
              : `blocker-role-filter-${opt.id}`
          "
          :aria-pressed="selectedRoleFilter === opt.id"
          @click="openBlockersForRole(opt.id, $event)"
        >
          {{ opt.label }} ({{ cardRoleFilterCount(opt.id) }})
        </button>
      </div>
    </header>

    <ClinicalGovernanceBanner
      ref="bannerRef"
      v-model="activeGovernanceSheet"
      data-testid="study-locks-readiness"
      class="study-locks-governance-banner"
      :status="readinessBannerStatus"
      :status-label="readinessBannerStatusLabel"
      status-test-id="study-locks-readiness-status"
      :gates="mappedReadinessGates"
      gates-test-id="study-locks-readiness-counts"
      :blocker-count="resolvedBlockerCount"
      blocker-action-id="btn-review-study-lock-blockers"
      blocker-action-test-id="study-locks-review-blockers"
      blocker-drawer-title="Study lock readiness blockers"
      :blocker-drawer-subtitle="studyCode"
      :teleport="false"
      aria-label="Study lock readiness"
      @open-sheet="handleOpenGovernanceSheet"
    >
      <template #blockers="{ close }">
        <LocksCloseoutReadinessCard
          v-if="
            readiness &&
            (resolvedBlockerCount > 0 || resolvedBlockers.length > 0)
          "
          v-model:role-filter="selectedRoleFilter"
          :study-code="studyCode"
          :apply-scope-ref="applyScopeRef"
          :readiness="readiness"
          :blockers="resolvedBlockers"
          :total-count="resolvedBlockerCount"
          :loading="blockerPage?.loading ?? false"
          :has-more="blockerPage?.hasMore ?? false"
          @load-more="blockerPage?.loadMore()"
          @navigate="close"
        />
      </template>
    </ClinicalGovernanceBanner>

    <div
      v-if="
        hasRouter && routerLinkComponent && workspaceQuickActions.length > 0
      "
      class="readiness-workspace-actions"
      data-testid="readiness-workspace-actions"
    >
      <span class="readiness-workspace-label">Workspace actions:</span>
      <component
        :is="routerLinkComponent"
        v-for="action in workspaceQuickActions"
        :key="action.id"
        :to="action.to"
        :data-testid="action.testId"
        class="btn btn-secondary readiness-workspace-btn"
      >
        {{ action.label }}
      </component>
    </div>
  </section>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ClinicalGovernanceBanner } from "ui";
import type {
  KernelLockMilestone,
  KernelLockReadiness,
} from "../../api/kernelApi";
import {
  buildReadinessWorkspaceQuickActions,
  estimateLockBlockerRoleFilterCount,
  LOCK_BLOCKER_ROLE_FILTERS,
  useOptionalBlockerRouter,
  type LockBlockerRoleFilter,
} from "../../canvas/lockBlockerRoutes";
import {
  resolveReadinessBlockerCount,
  type LockBlockerPageState,
  type useSignedKernelLock,
} from "../../composables/useSignedKernelLock";
import LocksCloseoutReadinessCard from "./LocksCloseoutReadinessCard.vue";

const props = withDefaults(
  defineProps<{
    canApply?: boolean;
    studyCode: string;
    applyScopeRef: string;
    selectedMilestone?: KernelLockMilestone;
    readiness: KernelLockReadiness | null;
    readinessLoading: boolean;
    readinessGates: ReturnType<
      typeof useSignedKernelLock
    >["readinessGates"]["value"];
    blockerPage?: LockBlockerPageState;
  }>(),
  {
    canApply: true,
    selectedMilestone: "InterimCut",
    blockerPage: undefined,
  }
);

const bannerRef = ref<{
  openSheet?: (sheet: string | null, trigger?: Event | null) => void;
} | null>(null);
const activeGovernanceSheet = ref<string | null>(null);
const selectedRoleFilter = ref<LockBlockerRoleFilter>("all");
const { hasRouter, routerLinkComponent, routeStudyCode } =
  useOptionalBlockerRouter(() => {});

const effectiveStudyCode = computed(
  () => props.studyCode || props.readiness?.study_code || routeStudyCode
);

const resolvedBlockerCount = computed(() => {
  if (!props.readiness || props.readiness.ready_for_lock) return 0;
  if (props.blockerPage) return props.blockerPage.totalCount;
  return resolveReadinessBlockerCount(props.readiness, props.selectedMilestone);
});

const resolvedBlockers = computed(
  () => props.blockerPage?.blockers ?? props.readiness?.blockers ?? []
);

const workspaceQuickActions = computed(() =>
  buildReadinessWorkspaceQuickActions(effectiveStudyCode.value, props.readiness)
);

function cardRoleFilterCount(filter: LockBlockerRoleFilter): number {
  return estimateLockBlockerRoleFilterCount(
    props.readiness,
    resolvedBlockers.value,
    resolvedBlockerCount.value,
    filter
  );
}

function openBlockersForRole(filter: LockBlockerRoleFilter, event?: Event) {
  selectedRoleFilter.value = filter;
  if (typeof bannerRef.value?.openSheet === "function") {
    bannerRef.value.openSheet("blockers", event ?? null);
  } else {
    activeGovernanceSheet.value = "blockers";
  }
  void props.blockerPage?.ensureLoaded();
}

function handleOpenGovernanceSheet(sheet: string | null) {
  if (sheet === "blockers") {
    void props.blockerPage?.ensureLoaded();
  }
}

watch(
  [() => props.applyScopeRef, () => props.selectedMilestone],
  ([nextScope, nextMilestone], [prevScope, prevMilestone]) => {
    if (nextScope === prevScope && nextMilestone === prevMilestone) return;
    selectedRoleFilter.value = "all";
  }
);

watch([activeGovernanceSheet, () => props.readiness], ([sheet]) => {
  if (
    sheet === "blockers" &&
    props.readiness &&
    !props.readiness.ready_for_lock
  ) {
    void props.blockerPage?.ensureLoaded();
  }
});

const readinessBannerStatus = computed(() => {
  if (props.readinessLoading) return "loading";
  return props.readiness?.ready_for_lock ? "ready" : "blocked";
});

const readinessBannerStatusLabel = computed(() => {
  if (props.readinessLoading) return "Checking lock readiness…";
  if (props.readiness?.ready_for_lock) return "Ready for Locked";
  return props.canApply
    ? "Blocked for Locked · Frozen available"
    : "Blocked for Locked";
});

const mappedReadinessGates = computed(() => {
  if (props.readinessLoading || !props.readiness) return [];
  return props.readinessGates.map((gate) => ({
    key: gate.key,
    label: gate.label,
    count: gate.count,
    testId: `readiness-gate-${gate.key}`,
  }));
});
</script>

<style scoped src="./locksSection.css"></style>
<style scoped src="./canvasBanners.css"></style>
