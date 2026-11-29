<template>
  <div v-if="readiness" class="readiness-drawer-content">
    <div
      v-if="readiness.blockers.length > 0"
      class="readiness-role-filters"
      data-testid="study-locks-blocker-filters"
      role="group"
      aria-label="Filter closeout blockers by role"
    >
      <button
        v-for="opt in LOCK_BLOCKER_ROLE_FILTERS"
        :key="opt.id"
        type="button"
        class="readiness-filter-pill tabular-nums"
        :class="{
          'readiness-filter-pill--active': roleFilter === opt.id,
        }"
        :data-testid="`blocker-role-filter-${opt.id}`"
        :aria-pressed="roleFilter === opt.id"
        @click="roleFilter = opt.id"
      >
        {{ opt.label }} ({{
          countLockBlockersForRoleFilter(readiness.blockers, opt.id)
        }})
      </button>
    </div>

    <p
      v-if="readiness.blockers.length > 0 && filteredBlockers.length === 0"
      class="status-line readiness-drawer-empty"
      data-testid="study-locks-no-filtered-blockers"
      role="status"
    >
      No blockers match this role filter.
    </p>

    <div
      v-else-if="showGroupedFinalGates && filteredBlockers.length > 0"
      class="readiness-groups"
      data-testid="study-locks-readiness-blockers"
    >
      <section
        v-for="group in readinessGroups"
        :key="group.id"
        class="readiness-group-card"
        :data-testid="group.testId"
        :aria-labelledby="group.headingId"
      >
        <header class="readiness-group-header">
          <h3 :id="group.headingId" class="readiness-group-title">
            {{ group.title }}
          </h3>
          <span
            :class="[
              'readiness-group-pill',
              'tabular-nums',
              group.blockers.length > 0
                ? 'readiness-group-pill--warn'
                : 'readiness-group-pill--ok',
            ]"
          >
            {{ group.pillText }}
          </span>
        </header>

        <div v-if="group.passSummary" class="readiness-pass-row tabular-nums">
          <span class="clinical-badge clinical-badge--verified">Passed</span>
          <span class="readiness-pass-text">
            {{ group.passSummary }}
          </span>
          <span v-if="group.passMeta" class="readiness-pass-meta">
            {{ group.passMeta }}
          </span>
        </div>

        <LocksReadinessChecklist
          v-if="group.blockers.length > 0"
          :blockers="group.blockers"
          :study-code="effectiveStudyCode"
          :index-offset="group.indexOffset"
          @navigate="emit('navigate')"
        />
      </section>
    </div>

    <LocksReadinessChecklist
      v-else-if="filteredBlockers.length > 0"
      :blockers="filteredBlockers"
      :study-code="effectiveStudyCode"
      list-test-id="study-locks-readiness-blockers"
      @navigate="emit('navigate')"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import type { KernelLockReadiness } from "../../api/kernelApi";
import {
  countLockBlockersForRoleFilter,
  LOCK_BLOCKER_ROLE_FILTERS,
  matchesLockBlockerRoleFilter,
  type LockBlockerRoleFilter,
} from "../../canvas/lockBlockerRoutes";
import {
  normalizeLockBlockerKind,
  toReadinessCount,
} from "../../composables/useSignedKernelLock";
import LocksReadinessChecklist from "./LocksReadinessChecklist.vue";

const props = defineProps<{
  studyCode: string;
  applyScopeRef: string;
  readiness: KernelLockReadiness | null;
}>();

const emit = defineEmits<{
  (e: "navigate"): void;
}>();

const COHORT_AND_SCHEDULE_KINDS = new Set([
  "ScreeningEnrollment",
  "UnopenedVisit",
]);

const roleFilter = ref<LockBlockerRoleFilter>("all");

watch(
  () => [props.applyScopeRef, props.readiness?.milestone],
  () => {
    roleFilter.value = "all";
  }
);

const effectiveStudyCode = computed(
  () => props.studyCode || props.readiness?.study_code || ""
);

const filteredBlockers = computed(() => {
  const all = props.readiness?.blockers ?? [];
  if (roleFilter.value === "all") return all;
  return all.filter((blocker) =>
    matchesLockBlockerRoleFilter(blocker, roleFilter.value)
  );
});

const showGroupedFinalGates = computed(
  () =>
    props.readiness?.milestone === "FinalDatabaseLock" &&
    roleFilter.value === "all"
);

const readinessGroups = computed(() => {
  const allBlockers = props.readiness?.blockers ?? [];
  const cohortBlockers = allBlockers.filter((blocker) =>
    COHORT_AND_SCHEDULE_KINDS.has(normalizeLockBlockerKind(blocker.kind))
  );
  const dataBlockers = allBlockers.filter(
    (blocker) =>
      !COHORT_AND_SCHEDULE_KINDS.has(normalizeLockBlockerKind(blocker.kind))
  );
  const openQueries = toReadinessCount(props.readiness?.open_query_count);

  return [
    {
      id: "cohort",
      testId: "readiness-group-cohort-schedule",
      headingId: "readiness-cohort-heading",
      title: "Cohort & Schedule Gates",
      pillText:
        cohortBlockers.length > 0
          ? `${cohortBlockers.length} ${cohortBlockers.length === 1 ? "issue" : "issues"} blocking`
          : "All clear",
      passSummary:
        cohortBlockers.length === 0
          ? "0 unresolved screening enrollments · scheduled visit windows clear"
          : null,
      passMeta: null,
      blockers: cohortBlockers,
      indexOffset: 0,
    },
    {
      id: "data",
      testId: "readiness-group-data-review",
      headingId: "readiness-data-heading",
      title: "Data, Queries & Review Gates",
      pillText: dataBlockers.length > 0 ? "Attention needed" : "All clear",
      passSummary:
        openQueries === 0
          ? "0 open queries · synchronous kernel projection"
          : null,
      passMeta: openQueries === 0 ? "Clean sync" : null,
      blockers: dataBlockers,
      indexOffset: cohortBlockers.length,
    },
  ];
});
</script>

<style scoped src="./locksSection.css"></style>
<style scoped src="./canvasBanners.css"></style>
