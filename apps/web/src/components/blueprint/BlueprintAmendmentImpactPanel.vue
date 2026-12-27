<template>
  <section
    id="blueprint-amendment-impact-panel"
    class="blueprint-live-panel"
    aria-labelledby="blueprint-amendment-impact-title"
  >
    <ClinicalGovernanceBanner
      id="blueprint-amendment-impact-banner"
      :status="bannerStatus"
      :status-label="bannerLabel"
      :summary="bannerSummary"
      aria-label="Blueprint amendment impact governance status"
    >
      <template #actions>
        <ClinicalGatedAction
          :permitted="canAnalyze"
          :reason="analyzeGateReason"
        >
          <template #default="{ disabled }">
            <button
              id="btn-open-blueprint-amendment-impact"
              type="button"
              class="btn blueprint-primary-btn"
              :disabled="disabled || analyzeMutation.isPending.value"
              @click="impactDrawerOpen = true"
            >
              Run amendment blast-radius dry-run
            </button>
          </template>
        </ClinicalGatedAction>
      </template>
    </ClinicalGovernanceBanner>

    <div class="blueprint-panel-header">
      <div>
        <h3 id="blueprint-amendment-impact-title" class="blueprint-panel-title">
          Amendment Blast-Radius Dry-Runs
        </h3>
        <p class="blueprint-panel-subtitle">
          Persisted Blueprint amendment impact assessments evaluating affected
          visits, forms, edit checks, and participants ({{ timezoneLabel }}).
        </p>
      </div>
    </div>

    <p
      v-if="impactsQuery.isError.value"
      id="blueprint-amendments-error"
      class="blueprint-error-note"
      role="alert"
    >
      {{
        impactsQuery.error.value?.message ||
        "Unable to load Blueprint amendment impact assessments."
      }}
    </p>
    <p v-else-if="!resolvedStudyKey" class="blueprint-muted-note" role="status">
      Select a clinical study with a resolved study key to run or inspect
      Blueprint amendment blast-radius assessments.
    </p>
    <p
      v-else-if="impactsQuery.isPending.value"
      class="blueprint-muted-note"
      role="status"
    >
      Loading persisted amendment impact assessments...
    </p>
    <p v-else-if="!impacts.length" class="blueprint-muted-note" role="status">
      No persisted amendment impact assessments recorded for this study yet.
    </p>
    <ClinicalDataTable
      v-else
      hide-header
      plain
      labelled-by="blueprint-amendment-impact-title"
      table-id="blueprint-amendment-impacts-table"
      table-class="data-table blueprint-tabular-table"
      :columns="columns"
      :data="impacts"
      row-key="assessment_id"
    >
      <template #cell-versions="{ row }">
        <strong class="tabular-num"
          >v{{ row.baseline_version }} → v{{ row.target_version }}</strong
        >
      </template>
      <template #cell-affected_visits="{ row }">
        <span class="tabular-num">{{ row.affected_visits.length }}</span>
      </template>
      <template #cell-affected_forms="{ row }">
        <span class="tabular-num">{{ row.affected_forms.length }}</span>
      </template>
      <template #cell-affected_participants="{ row }">
        <span class="tabular-num">{{ participantCount(row) }}</span>
      </template>
      <template #cell-preserves_prior_evidence="{ row }">
        <span
          class="clinical-badge"
          :class="evidenceStates[evidenceState(row)].badgeClass"
        >
          {{ evidenceStates[evidenceState(row)].badge }}
        </span>
        <small v-if="riskReasons(row)" class="blueprint-muted-note">
          {{ riskReasons(row) }}
        </small>
      </template>
      <template #cell-evaluated_at_utc="{ row }">
        <ClinicalTimestamp
          :value="row.evaluated_at_utc"
          :timezone="timezoneLabel"
        />
      </template>
    </ClinicalDataTable>

    <BlueprintAmendmentDrawer
      :is-open="impactDrawerOpen"
      :pending="analyzeMutation.isPending.value"
      :error-message="analyzeError"
      :baseline-version-hint="baselineVersionHint"
      :target-version-hint="targetVersionHint"
      @close="impactDrawerOpen = false"
      @submit="submitImpactAnalysis"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalGatedAction,
  ClinicalGovernanceBanner,
  ClinicalTimestamp,
} from "ui/components";
import { resolveDisplayTimeZone } from "ui/clinical";
import {
  useAnalyzeAmendmentImpactMutation,
  useBlueprintAmendmentImpactsQuery,
  type AmendmentBlastRadiusReport,
} from "../../composables/useBlueprintQueries";
import { useAuthStore } from "../../stores/auth";
import { useToastStore } from "../../stores/toasts.js";
import { isUuidLike } from "../../utils/uuidScope";
import BlueprintAmendmentDrawer from "./BlueprintAmendmentDrawer.vue";
import "./productGovernancePanel.css";

const props = defineProps<{
  studyKey?: string | null;
  baselineVersionHint?: string | null;
  targetVersionHint?: string | null;
}>();

const authStore = useAuthStore();
const toasts = useToastStore();
const timezoneLabel = resolveDisplayTimeZone();

const resolvedStudyKey = computed<string | null>(() => {
  const raw = props.studyKey?.trim() ?? "";
  return isUuidLike(raw) ? raw : null;
});
const tenantKey = computed<string>(() => {
  const raw = authStore.identity?.tenantId;
  return typeof raw === "string" ? raw.trim() : "";
});

const impactsQuery = useBlueprintAmendmentImpactsQuery(resolvedStudyKey);
const analyzeMutation = useAnalyzeAmendmentImpactMutation();
const impacts = computed<AmendmentBlastRadiusReport[]>(
  () => impactsQuery.data.value ?? []
);

const canAnalyze = computed<boolean>(() =>
  Boolean(resolvedStudyKey.value && tenantKey.value)
);
const analyzeGateReason = computed<string>(() =>
  canAnalyze.value
    ? ""
    : "An active study key and tenant context are required to run amendment impact analysis."
);

// Nothing collected was examined unless Kernel compared the two versions, and
// a missing comparison must never read as a safe one.
type EvidenceState = "preserved" | "at-risk" | "not-assessed";
const evidenceStates: Record<
  EvidenceState,
  { badge: string; badgeClass: string; banner: string }
> = {
  preserved: {
    badge: "Preserved",
    badgeClass: "clinical-badge--verified",
    banner: "Evidence Preserved",
  },
  "at-risk": {
    badge: "Regression Risk",
    badgeClass: "clinical-badge--error",
    banner: "Regression Alert",
  },
  "not-assessed": {
    badge: "Not assessed",
    badgeClass: "clinical-badge--warning",
    banner: "Evidence Not Assessed",
  },
};
const riskReasonLabels: Record<string, string> = {
  not_assessed: "nothing was compared; promote both versions and run it again",
  earlier_rule: "assessed under an earlier rule; run it again",
  no_baseline: "no earlier version to compare with",
  baseline_unverified: "the baseline version was never promoted",
  target_unverified: "the target version was never promoted",
  historical_view: "assessed as of an earlier time",
  assessment_incomplete: "the comparison was incomplete",
  evidence_masked: "some affected evidence is hidden from you",
  visit_removed: "a visit is removed",
  form_removed: "a form is removed",
  element_removed: "part of the design is removed",
  collected_evidence_affected: "collected data depends on the change",
  design_gap: "the amended design has an error",
  projection_affected: "dataset records change",
  validation_error_opened: "collected data now fails a check",
  edit_check_regressed: "an edit check behaves differently",
};
function riskReasons(report: AmendmentBlastRadiusReport): string {
  return (report.evidence_risk_reasons ?? [])
    .map((reason) => riskReasonLabels[reason] ?? reason.replaceAll("_", " "))
    .join("; ");
}
function evidenceState(report: AmendmentBlastRadiusReport): EvidenceState {
  if (
    !report.simulation_result_hash ||
    report.evidence_risk_reasons?.includes("earlier_rule")
  ) {
    return "not-assessed";
  }
  return report.preserves_prior_evidence ? "preserved" : "at-risk";
}
function participantCount(report: AmendmentBlastRadiusReport): string {
  return report.affected_participant_count?.toString() ?? "Not assessed";
}

// The service lists assessments oldest first.
const latestImpact = computed<AmendmentBlastRadiusReport | undefined>(() =>
  impacts.value.reduce<AmendmentBlastRadiusReport | undefined>(
    (latest, impact) =>
      !latest ||
      Date.parse(impact.evaluated_at_utc) >= Date.parse(latest.evaluated_at_utc)
        ? impact
        : latest,
    undefined
  )
);

const bannerStatus = computed<"loading" | "ready" | "blocked">(() => {
  if (impactsQuery.isPending.value && resolvedStudyKey.value) return "loading";
  const latest = latestImpact.value;
  if (latest && evidenceState(latest) !== "preserved") return "blocked";
  return resolvedStudyKey.value ? "ready" : "blocked";
});
const bannerLabel = computed<string>(() => {
  if (!resolvedStudyKey.value) return "Scope Required";
  const latest = latestImpact.value;
  if (!latest) return "No Dry-Runs Yet";
  return evidenceStates[evidenceState(latest)].banner;
});
const bannerSummary = computed<string>(() => {
  if (!resolvedStudyKey.value) {
    return "Resolve a study key to simulate amendment blast-radius in Cadence Blueprint.";
  }
  const latest = latestImpact.value;
  if (!latest) {
    return "Run a blast-radius dry-run to preview affected visits, forms, and subjects.";
  }
  const versions = `Latest assessment v${latest.baseline_version} → v${latest.target_version}`;
  if (evidenceState(latest) === "not-assessed") {
    return `${versions}: ${riskReasons(latest) || riskReasonLabels.not_assessed}.`;
  }
  return `${versions}: ${latest.affected_visits.length} visit(s), ${latest.affected_forms.length} form(s), ${latest.affected_participant_count ?? "unknown"} participant(s).`;
});

const columns = [
  { key: "versions", label: "Amendment", rowHeader: true },
  { key: "affected_visits", label: "Visits", align: "right" },
  { key: "affected_forms", label: "Forms", align: "right" },
  { key: "affected_participants", label: "Participants", align: "right" },
  { key: "preserves_prior_evidence", label: "Prior Evidence" },
  { key: "evaluated_at_utc", label: `Evaluated (${timezoneLabel})` },
];

const impactDrawerOpen = ref(false);
const analyzeError = ref("");

async function submitImpactAnalysis(payload: {
  baselineVersion: string;
  targetVersion: string;
  baselineVisits: string[];
  targetVisits: string[];
  baselineForms: string[];
  targetForms: string[];
  reasonForChange: string;
}) {
  if (!resolvedStudyKey.value || !tenantKey.value) return;
  analyzeError.value = "";
  try {
    const report = await analyzeMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: resolvedStudyKey.value,
      baselineVersion: payload.baselineVersion,
      targetVersion: payload.targetVersion,
      baselineVisits: payload.baselineVisits,
      targetVisits: payload.targetVisits,
      baselineForms: payload.baselineForms,
      targetForms: payload.targetForms,
      baselineEditChecks: [],
      targetEditChecks: [],
      regressionCases: [],
      reasonForChange: payload.reasonForChange,
      saveSimulationReport: true,
    });
    impactDrawerOpen.value = false;
    toasts.push({
      tone: "success",
      title: `Amendment impact analyzed (v${report.baseline_version} → v${report.target_version})`,
      message: `${report.affected_forms.length} affected form(s), ${report.affected_visits.length} affected visit(s).`,
    });
  } catch (err) {
    analyzeError.value =
      err instanceof Error ? err.message : "Amendment impact analysis failed.";
    toasts.apiError("Amendment impact analysis failed", err);
  }
}
</script>
