<script setup lang="ts">
import { computed, ref } from "vue";
import SignatureCaptureModal from "../SignatureCaptureModal.vue";
import AssureGovernanceRail from "./AssureGovernanceRail.vue";
import AssureQualityModals from "./AssureQualityModals.vue";
import AssureQualityTables from "./AssureQualityTables.vue";
import {
  useAssembleInspectionBinderMutation,
  useAssureCapasQuery,
  useAssureCtqFactorsQuery,
  useCloseAssureCapaMutation,
  useEvaluateLockReadinessMutation,
  useLockStudyMutation,
  useOpenAssureCapaMutation,
  useRegisterCtqFactorMutation,
  type AssureCapaSummary,
  type InspectionBinderSummary,
  type LockReadinessSnapshot,
  type StudyLockEnforcementResult,
} from "../../composables/useAssureQualityQueries";
import { useAssureQualityScope } from "./useAssureQualityScope";
import "./assureQualityWorkbench.css";

const scope = useAssureQualityScope();
const { studyKey, studyDisplayLabel, tenantKey, signerDisplayName } = scope;

const ctqQuery = useAssureCtqFactorsQuery(studyKey);
const capasQuery = useAssureCapasQuery(studyKey);
const registerCtqMutation = useRegisterCtqFactorMutation();
const openCapaMutation = useOpenAssureCapaMutation();
const closeCapaMutation = useCloseAssureCapaMutation();
const evalReadinessMutation = useEvaluateLockReadinessMutation();
const lockStudyMutation = useLockStudyMutation();
const binderMutation = useAssembleInspectionBinderMutation();

const ctqFactors = computed(() => ctqQuery.data.value ?? []);
const capas = computed(() => capasQuery.data.value ?? []);

const readiness = ref<LockReadinessSnapshot | null>(null);
const lockResult = ref<StudyLockEnforcementResult | null>(null);
const binderResult = ref<InspectionBinderSummary | null>(null);
const banner = ref<{ tone: "success" | "error"; text: string } | null>(null);
const ctqModalOpen = ref(false);
const capaModalOpen = ref(false);
const closeCapaTarget = ref<AssureCapaSummary | null>(null);
const signatureAction = ref<"lock" | "binder" | null>(null);

function setBanner(tone: "success" | "error", text: string): void {
  banner.value = { tone, text };
}

function errorMessage(err: unknown, fallback: string): string {
  return err instanceof Error && err.message ? err.message : fallback;
}

async function handleRefresh(): Promise<void> {
  await Promise.all([
    ctqQuery.refetch(),
    capasQuery.refetch(),
    scope.capabilitiesQuery.refetch(),
  ]);
}

async function handleRegisterCtq(payload: {
  factorCode: string;
  title: string;
  riskLevel: string;
  toleranceLimit: string;
  reasonForChange: string;
}): Promise<void> {
  if (!studyKey.value || !tenantKey.value) return;
  try {
    await registerCtqMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: studyKey.value,
      ...payload,
    });
    ctqModalOpen.value = false;
    setBanner("success", `Registered CTQ factor ${payload.factorCode}.`);
  } catch (err) {
    setBanner("error", errorMessage(err, "Unable to register CTQ factor."));
  }
}

async function handleOpenCapa(payload: {
  ctqFactorId: string;
  capaCode: string;
  severity: string;
  summary: string;
  reasonForChange: string;
}): Promise<void> {
  if (!studyKey.value || !tenantKey.value) return;
  try {
    await openCapaMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: studyKey.value,
      ...payload,
    });
    capaModalOpen.value = false;
    setBanner("success", `Opened CAPA record ${payload.capaCode}.`);
  } catch (err) {
    setBanner("error", errorMessage(err, "Unable to open CAPA record."));
  }
}

async function handleCloseCapa(resolutionReason: string): Promise<void> {
  const target = closeCapaTarget.value;
  if (!target?.capa_id || !studyKey.value || !tenantKey.value) return;
  try {
    await closeCapaMutation.mutateAsync({
      capaId: target.capa_id,
      tenantKey: tenantKey.value,
      studyKey: studyKey.value,
      resolutionReason,
    });
    closeCapaTarget.value = null;
    setBanner("success", `Closed CAPA ${target.capa_code}.`);
  } catch (err) {
    setBanner("error", errorMessage(err, "Unable to close CAPA record."));
  }
}

async function handleEvaluateReadiness(): Promise<void> {
  if (!studyKey.value || !tenantKey.value) return;
  try {
    readiness.value = await evalReadinessMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: studyKey.value,
      reasonForChange: "Evaluate database lock readiness",
    });
    setBanner("success", "Lock readiness snapshot updated.");
  } catch (err) {
    setBanner("error", errorMessage(err, "Unable to evaluate lock readiness."));
  }
}

async function executeSignedLock(
  sigToken: string,
  reasonForChange: string
): Promise<void> {
  lockResult.value = await lockStudyMutation.mutateAsync({
    tenantKey: tenantKey.value,
    studyKey: studyKey.value!,
    signerDisplayName: signerDisplayName.value,
    reasonForChange,
    sigToken,
  });
  setBanner("success", "Study database lock executed.");
}

async function executeSignedBinder(
  sigToken: string,
  reasonForChange: string
): Promise<void> {
  binderResult.value = await binderMutation.mutateAsync({
    tenantKey: tenantKey.value,
    studyKey: studyKey.value!,
    studyCode: studyDisplayLabel.value,
    signerDisplayName: signerDisplayName.value,
    reasonForChange,
    sigToken,
  });
  setBanner("success", "Inspection binder compiled and verified.");
}

const qualitySignConfig = computed(() => ({
  url:
    signatureAction.value === "lock"
      ? studyKey.value
        ? `/api/v1/assure/studies/${encodeURIComponent(studyKey.value)}/lock`
        : ""
      : "/api/v1/assure/inspection-binder",
  semantic:
    signatureAction.value === "lock"
      ? "ASSURE_STUDY_LOCK"
      : "ASSURE_INSPECTION_BINDER",
  attestation: scope.buildQualityAttestation(
    signatureAction.value,
    readiness.value?.evaluated_at_utc
      ? `Snapshot ${readiness.value.evaluated_at_utc.slice(0, 19)}Z`
      : undefined,
    lockResult.value?.signature_receipt_id ||
      binderResult.value?.binder_digest_sha256
  ),
}));

async function handleSignedQualityAction(
  sigToken: string,
  _meaningCode: string,
  metadata: { signingReason?: string; meaningLabel?: string }
): Promise<unknown> {
  const action = signatureAction.value;
  if (!action || !sigToken.trim() || !studyKey.value || !tenantKey.value) {
    throw new Error("Missing study scope or Part 11 signature token.");
  }
  const reason = (
    metadata.signingReason ||
    metadata.meaningLabel ||
    "Governed quality action"
  ).trim();
  if (action === "lock") {
    await executeSignedLock(sigToken.trim(), reason);
    return lockResult.value;
  }
  await executeSignedBinder(sigToken.trim(), reason);
  return binderResult.value;
}
</script>

<template>
  <section class="assure-workbench" aria-labelledby="assure-quality-heading">
    <header class="assure-header">
      <div>
        <h1 id="assure-quality-heading" class="assure-header-title">
          Quality management
        </h1>
        <div class="assure-header-meta">
          <span class="assure-scope-chip">{{ studyDisplayLabel }}</span>
          <span class="assure-scope-chip">{{
            scope.siteDisplayLabel.value
          }}</span>
          <span>Timestamps in UTC (Local: {{ scope.timezoneLabel }})</span>
        </div>
      </div>
      <button
        type="button"
        class="assure-btn assure-btn-secondary"
        :disabled="!studyKey || ctqQuery.isFetching.value"
        @click="handleRefresh"
      >
        Refresh
      </button>
    </header>

    <div
      v-if="banner"
      role="status"
      :class="
        banner.tone === 'success'
          ? 'assure-banner assure-banner-success'
          : 'assure-banner assure-banner-error'
      "
    >
      {{ banner.text }}
    </div>

    <div class="assure-grid">
      <AssureQualityTables
        :can-write-ctq="scope.canWriteCtq.value"
        :can-write-capa="scope.canWriteCapa.value"
        :ctq-factors="ctqFactors"
        :capas="capas"
        @open-ctq-modal="ctqModalOpen = true"
        @open-capa-modal="capaModalOpen = true"
        @close-capa="closeCapaTarget = $event"
      />
      <AssureGovernanceRail
        :can-evaluate-lock-readiness="scope.canEvaluateLockReadiness.value"
        :can-enforce-lock="scope.canEnforceLock.value"
        :can-export-inspection-binder="scope.canExportInspectionBinder.value"
        :readiness="readiness"
        :lock-result="lockResult"
        :binder-result="binderResult"
        :evaluating-readiness="evalReadinessMutation.isPending.value"
        :locking-study="lockStudyMutation.isPending.value"
        :assembling-binder="binderMutation.isPending.value"
        @evaluate-readiness="handleEvaluateReadiness"
        @request-lock="signatureAction = 'lock'"
        @request-binder="signatureAction = 'binder'"
      />
    </div>

    <AssureQualityModals
      v-model:ctq-modal-open="ctqModalOpen"
      v-model:capa-modal-open="capaModalOpen"
      :close-capa-target="closeCapaTarget"
      :ctq-factors="ctqFactors"
      :submitting-ctq="registerCtqMutation.isPending.value"
      :submitting-capa="openCapaMutation.isPending.value"
      :closing-capa="closeCapaMutation.isPending.value"
      @cancel-close-capa="closeCapaTarget = null"
      @submit-ctq="handleRegisterCtq"
      @submit-capa="handleOpenCapa"
      @submit-close-capa="handleCloseCapa"
    />

    <SignatureCaptureModal
      v-if="signatureAction"
      :is-open="Boolean(signatureAction)"
      :attestation="qualitySignConfig.attestation"
      :action-url="qualitySignConfig.url"
      :semantic-action="qualitySignConfig.semantic"
      :on-sign="handleSignedQualityAction"
      @cancel="signatureAction = null"
      @success="signatureAction = null"
    />
  </section>
</template>
