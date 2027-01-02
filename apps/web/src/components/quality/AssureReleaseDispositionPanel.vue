<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalDataTable,
  type Part11AttestationContext,
} from "ui/components";
import SignatureCaptureModal from "../SignatureCaptureModal.vue";
import type { AssureCapaSummary } from "../../composables/useAssureQualityQueries";
import {
  formatAssureAccessError,
  useAssureKriEvaluationsQuery,
} from "../../composables/useAssureKriQueries";
import {
  useAssureReleaseDispositionsQuery,
  useRecordReleaseDispositionMutation,
} from "../../composables/useAssureDispositionQueries";
import { formatUtcTimestamp } from "./assureQualityFormatting";
import { DISPOSITION_TABLE_COLUMNS, toNumeric } from "./assureKriFormatting";
import AssureReleaseDispositionModal, {
  type ReleaseDispositionDraft,
} from "./AssureReleaseDispositionModal.vue";

const props = defineProps<{
  studyKey: string | null;
  tenantKey: string;
  timezoneLabel: string;
  capas: readonly AssureCapaSummary[];
  canReadDisposition: boolean;
  canWriteDisposition: boolean;
  canReadKri: boolean;
  buildDispositionAttestation: (
    versionHint?: string,
    digestHint?: string
  ) => Part11AttestationContext;
}>();

const emit = defineEmits<{
  (e: "notify", payload: { tone: "success" | "error"; text: string }): void;
}>();

const studyKeyRef = computed(() => props.studyKey);
const canReadDispositionRef = computed(() => props.canReadDisposition);
const canReadKriRef = computed(() => props.canReadKri);

const dispositionsQuery = useAssureReleaseDispositionsQuery(
  studyKeyRef,
  canReadDispositionRef
);
const evaluationsQuery = useAssureKriEvaluationsQuery(
  studyKeyRef,
  undefined,
  canReadKriRef
);
const recordMutation = useRecordReleaseDispositionMutation();

const dispositions = computed(() => dispositionsQuery.data.value ?? []);
const openBlockingCapaCount = computed(
  () =>
    props.capas.filter((c) => (c.status || "").toLowerCase() !== "closed")
      .length
);
const unresolvedSevereKriCount = computed(() =>
  (evaluationsQuery.data.value ?? []).reduce(
    (acc, item) => acc + toNumeric(item.severe_group_count),
    0
  )
);

const loadError = computed(() =>
  dispositionsQuery.error.value
    ? formatAssureAccessError(
        dispositionsQuery.error.value,
        "Unable to load release dispositions."
      )
    : null
);

const modalOpen = ref(false);
const pendingSignDraft = ref<ReleaseDispositionDraft | null>(null);

function handleDraftSubmitted(draft: ReleaseDispositionDraft): void {
  pendingSignDraft.value = draft;
  modalOpen.value = false;
}

const dispositionAttestation = computed(() =>
  props.buildDispositionAttestation(
    pendingSignDraft.value?.useRevision || "Release Disposition"
  )
);

async function handleSignedDisposition(
  sigToken: string,
  _meaningCode: string,
  metadata: { signingReason?: string; meaningLabel?: string }
): Promise<unknown> {
  const draft = pendingSignDraft.value;
  if (!draft || !sigToken.trim() || !props.studyKey || !props.tenantKey) {
    throw new Error("Missing study scope or Part 11 signature token.");
  }
  const reason = (
    draft.reasonForChange ||
    metadata.signingReason ||
    metadata.meaningLabel ||
    "Release disposition sign-off"
  ).trim();
  const result = await recordMutation.mutateAsync({
    tenantKey: props.tenantKey,
    studyKey: props.studyKey,
    useRevision: draft.useRevision,
    riskLevel: draft.riskLevel,
    controlEvidenceSummary: draft.controlEvidenceSummary || null,
    residualRiskRationale: draft.residualRiskRationale,
    requiredActivitiesSatisfied: draft.requiredActivitiesSatisfied,
    linkedCapaIds: props.capas
      .filter((c) => (c.status || "").toLowerCase() !== "closed")
      .map((c) => c.capa_id),
    linkedKriEvaluationIds: (evaluationsQuery.data.value ?? []).map(
      (e) => e.evaluation_id
    ),
    reasonForChange: reason,
    sigToken: sigToken.trim(),
    idempotencyKey: draft.idempotencyKey,
  });
  pendingSignDraft.value = null;
  emit("notify", {
    tone: "success",
    text: `Recorded signed release disposition for ${result.use_revision}.`,
  });
  return result;
}
</script>

<template>
  <div class="assure-column">
    <div v-if="!canReadDisposition" class="assure-banner" role="status">
      Your current study role does not include release disposition read access.
      Contact your Study Administrator if access is required.
    </div>
    <div
      v-else-if="loadError"
      class="assure-banner assure-banner-error"
      role="alert"
    >
      {{ loadError }}
    </div>

    <section
      v-if="canReadDisposition"
      class="assure-card"
      aria-labelledby="assure-disposition-heading"
    >
      <div class="assure-card-header">
        <div>
          <h2 id="assure-disposition-heading" class="assure-card-title">
            Release Dispositions
          </h2>
          <p class="assure-card-subtitle assure-tabular">
            Open blocking CAPAs: {{ openBlockingCapaCount }} · Unresolved severe
            KRIs: {{ unresolvedSevereKriCount }} · Local: {{ timezoneLabel }}
          </p>
        </div>
        <button
          v-if="canWriteDisposition"
          id="btn-record-release-disposition"
          type="button"
          class="assure-btn assure-btn-primary"
          @click="modalOpen = true"
        >
          Record Release Disposition
        </button>
      </div>
      <div class="assure-card-body">
        <ClinicalDataTable
          plain
          density="compact"
          :interactive-rows="false"
          title="Release Dispositions"
          aria-label="Release Dispositions"
          :columns="DISPOSITION_TABLE_COLUMNS"
          :data="dispositions"
          row-key="disposition_id"
          empty-message="No release dispositions recorded for this study."
        >
          <template #cell-use_revision="{ row }">
            <span class="assure-mono">{{ row.use_revision }}</span>
          </template>
          <template #cell-open_blocking_capa_count="{ row }">
            <span class="assure-tabular">{{
              row.open_blocking_capa_count
            }}</span>
          </template>
          <template #cell-unresolved_severe_kri_count="{ row }">
            <span class="assure-tabular">{{
              row.unresolved_severe_kri_count
            }}</span>
          </template>
          <template #cell-decided_at_utc="{ row }">
            <span class="assure-tabular">
              {{ formatUtcTimestamp(row.decided_at_utc) }} ({{ timezoneLabel }})
            </span>
          </template>
        </ClinicalDataTable>
      </div>
    </section>

    <AssureReleaseDispositionModal
      v-model="modalOpen"
      @submit="handleDraftSubmitted"
    />

    <SignatureCaptureModal
      v-if="pendingSignDraft"
      :is-open="Boolean(pendingSignDraft)"
      :attestation="dispositionAttestation"
      action-url="/api/v1/assure/release-dispositions"
      semantic-action="ATTEST_RELEASE_DISPOSITION"
      :on-sign="handleSignedDisposition"
      @cancel="pendingSignDraft = null"
      @success="pendingSignDraft = null"
    />
  </div>
</template>
