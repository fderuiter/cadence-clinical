<template>
  <div
    v-if="readiness && (resolvedTotalCount > 0 || displayedBlockers.length > 0)"
    class="readiness-groups"
    data-testid="study-locks-readiness-blockers"
  >
    <p
      v-if="loading && displayedBlockers.length === 0"
      class="status-line"
      role="status"
    >
      Loading readiness blockers…
    </p>
    <template v-else>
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
              group.totalIssues > 0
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

        <LockBlockerList
          v-if="group.blockers.length > 0"
          :blockers="group.blockers"
          list-class="readiness-blockers"
          badge-test-id-prefix="blocker-kind-"
        />
      </section>

      <div
        v-if="hasMore || resolvedTotalCount > displayedBlockers.length"
        class="readiness-pagination-footer tabular-nums"
        data-testid="study-locks-blockers-pagination"
      >
        <span class="readiness-pagination-summary">
          Showing {{ displayedBlockers.length }} of
          {{ resolvedTotalCount }} blockers
        </span>
        <button
          v-if="hasMore"
          type="button"
          class="btn btn-secondary"
          data-testid="study-locks-load-more-blockers"
          :disabled="loading"
          @click="emit('loadMore')"
        >
          {{ loading ? "Loading blockers…" : "Load more blockers" }}
        </button>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import type {
  KernelLockBlocker,
  KernelLockReadiness,
} from "../../api/kernelApi";
import {
  normalizeLockBlockerKind,
  resolveReadinessBlockerCount,
  toReadinessCount,
} from "../../composables/useSignedKernelLock";
import LockBlockerList from "./LockBlockerList.vue";

const props = withDefaults(
  defineProps<{
    readiness: KernelLockReadiness | null;
    blockers?: KernelLockBlocker[];
    totalCount?: number;
    loading?: boolean;
    hasMore?: boolean;
  }>(),
  {
    blockers: undefined,
    totalCount: undefined,
    loading: false,
    hasMore: false,
  }
);

const emit = defineEmits<{
  (e: "loadMore"): void;
}>();

const COHORT_AND_SCHEDULE_KINDS = new Set([
  "ScreeningEnrollment",
  "UnopenedVisit",
]);

const displayedBlockers = computed(
  () => props.blockers ?? props.readiness?.blockers ?? []
);

const resolvedTotalCount = computed(() =>
  props.totalCount !== undefined
    ? props.totalCount
    : resolveReadinessBlockerCount(props.readiness)
);

const readinessGroups = computed(() => {
  const allBlockers = displayedBlockers.value;
  const cohortBlockers = allBlockers.filter((blocker) =>
    COHORT_AND_SCHEDULE_KINDS.has(normalizeLockBlockerKind(blocker.kind))
  );
  const dataBlockers = allBlockers.filter(
    (blocker) =>
      !COHORT_AND_SCHEDULE_KINDS.has(normalizeLockBlockerKind(blocker.kind))
  );
  const openQueries = toReadinessCount(props.readiness?.open_query_count);
  const cohortGateTotal =
    toReadinessCount(props.readiness?.screening_enrollment_count) +
    toReadinessCount(props.readiness?.unopened_visit_count);
  const totalCohortIssues = Math.max(cohortGateTotal, cohortBlockers.length);
  const dataGateTotal =
    openQueries +
    toReadinessCount(props.readiness?.missing_required_item_count) +
    toReadinessCount(props.readiness?.unverified_value_count) +
    toReadinessCount(props.readiness?.unreviewed_value_count) +
    toReadinessCount(props.readiness?.unsigned_form_count) +
    toReadinessCount(props.readiness?.open_error_finding_count);
  const totalDataIssues = Math.max(dataGateTotal, dataBlockers.length);

  return [
    {
      id: "cohort",
      testId: "readiness-group-cohort-schedule",
      headingId: "readiness-cohort-heading",
      title: "Cohort & Schedule Gates",
      totalIssues: totalCohortIssues,
      pillText:
        totalCohortIssues > 0
          ? `${totalCohortIssues} ${totalCohortIssues === 1 ? "issue" : "issues"} blocking`
          : "All clear",
      passSummary:
        totalCohortIssues === 0
          ? "0 unresolved screening enrollments · scheduled visit windows clear"
          : null,
      passMeta: null,
      blockers: cohortBlockers,
    },
    {
      id: "data",
      testId: "readiness-group-data-review",
      headingId: "readiness-data-heading",
      title: "Data, Queries & Review Gates",
      totalIssues: totalDataIssues,
      pillText: totalDataIssues > 0 ? "Attention needed" : "All clear",
      passSummary:
        openQueries === 0
          ? "0 open queries · synchronous kernel projection"
          : null,
      passMeta: openQueries === 0 ? "Clean sync" : null,
      blockers: dataBlockers,
    },
  ];
});
</script>

<style scoped src="./locksSection.css"></style>
<style scoped src="./canvasBanners.css"></style>
<style scoped>
.readiness-pagination-footer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 12px;
  padding: 8px 12px;
  border-top: 1px solid var(--semantic-color-border);
  font-size: 0.8125rem;
  color: var(--semantic-color-text-muted);
}
</style>
