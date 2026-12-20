<template>
  <section
    id="atlas-document-governance-panel"
    class="atlas-governance-panel"
    aria-labelledby="atlas-document-governance-title"
  >
    <ClinicalGovernanceBanner
      id="atlas-completeness-banner"
      :status="bannerStatus"
      :status-label="bannerLabel"
      :summary="bannerSummary"
      aria-label="Atlas eTMF filing completeness status"
    >
      <template #actions>
        <ClinicalGatedAction :permitted="canFile" :reason="fileGateReason">
          <template #default="{ disabled }">
            <button
              id="btn-open-atlas-file-doc"
              type="button"
              class="btn atlas-primary-btn"
              :disabled="disabled || fileDocMutation.isPending.value"
              @click="fileDrawerOpen = true"
            >
              File essential document
            </button>
          </template>
        </ClinicalGatedAction>
      </template>
    </ClinicalGovernanceBanner>

    <div class="atlas-panel-header">
      <div>
        <h3 id="atlas-document-governance-title" class="atlas-panel-title">
          Atlas Essential Documents &amp; Filing Completeness
        </h3>
        <p class="atlas-panel-subtitle">
          Authoritative DIA Reference Model artifacts persisted in Cadence Atlas
          ({{ timezoneLabel }}).
        </p>
      </div>
    </div>

    <p
      v-if="documentsQuery.isError.value"
      id="atlas-documents-error"
      class="atlas-error-note"
      role="alert"
    >
      {{
        documentsQuery.error.value?.message ||
        "Unable to load Atlas essential documents."
      }}
    </p>
    <p
      v-else-if="documentsQuery.isPending.value"
      class="atlas-muted-note"
      role="status"
    >
      Loading Atlas essential documents...
    </p>
    <p v-else-if="!documents.length" class="atlas-muted-note" role="status">
      No Atlas essential documents filed for this study scope yet.
    </p>
    <ClinicalDataTable
      v-else
      hide-header
      plain
      labelled-by="atlas-document-governance-title"
      table-id="atlas-documents-table"
      table-class="data-table atlas-tabular-table"
      :columns="documentColumns"
      :data="documents"
      row-key="document_id"
    >
      <template #cell-tmf_zone_code="{ row }">
        <code class="mono-code">{{ row.tmf_zone_code }}</code>
      </template>
      <template #cell-version_index="{ row }">
        <span class="tabular-num">v{{ row.version_index }}</span>
      </template>
      <template #cell-status="{ row }">
        <span class="clinical-badge clinical-badge--verified">
          {{ formatClinicalStatus(row.status) }}
        </span>
      </template>
      <template #cell-filed_at_utc="{ row }">
        <ClinicalTimestamp
          :value="row.filed_at_utc"
          :timezone="timezoneLabel"
        />
      </template>
      <template #cell-actions="{ row }">
        <button
          :id="`btn-atlas-sig-evidence-${row.document_id}`"
          type="button"
          class="btn btn-secondary btn-sm"
          @click="selectedEvidenceDocId = row.document_id"
        >
          Signature evidence
        </button>
      </template>
    </ClinicalDataTable>

    <ClinicalDrawer
      :is-open="Boolean(selectedEvidenceDocId)"
      :teleport="false"
      title="21 CFR Part 11 Signature Evidence"
      subtitle="Cryptographic attestation and hash manifest from Cadence Atlas."
      @close="selectedEvidenceDocId = null"
    >
      <p v-if="signatureEvidenceQuery.isPending.value" role="status">
        Loading signature evidence...
      </p>
      <p
        v-else-if="signatureEvidenceQuery.isError.value"
        class="atlas-error-note"
        role="alert"
      >
        {{
          signatureEvidenceQuery.error.value?.message ||
          "Unable to load signature evidence."
        }}
      </p>
      <dl v-else-if="signatureEvidence" class="atlas-evidence-grid">
        <div>
          <dt>Document</dt>
          <dd>{{ signatureEvidence.artifact_name }}</dd>
        </div>
        <div>
          <dt>TMF Code</dt>
          <dd class="mono-code">{{ signatureEvidence.tmf_zone_code }}</dd>
        </div>
        <div>
          <dt>Content SHA-256</dt>
          <dd class="mono-code">{{ signatureEvidence.sha256_digest }}</dd>
        </div>
        <div>
          <dt>Signed Status</dt>
          <dd>{{ signatureEvidence.is_signed ? "Signed" : "Unsigned" }}</dd>
        </div>
        <div>
          <dt>Signer</dt>
          <dd>{{ signatureEvidence.signer || "—" }}</dd>
        </div>
        <div>
          <dt>Signed At ({{ timezoneLabel }})</dt>
          <dd>
            <ClinicalTimestamp
              v-if="signatureEvidence.signed_at_utc"
              :value="signatureEvidence.signed_at_utc"
              :timezone="timezoneLabel"
            />
            <span v-else>—</span>
          </dd>
        </div>
        <div>
          <dt>Manifestation</dt>
          <dd>{{ signatureEvidence.signature_manifestation || "—" }}</dd>
        </div>
      </dl>
    </ClinicalDrawer>

    <AtlasFileDocumentDrawer
      :is-open="fileDrawerOpen"
      :pending="fileDocMutation.isPending.value"
      :error-message="fileError"
      @close="fileDrawerOpen = false"
      @submit="submitDocument"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalDrawer,
  ClinicalGatedAction,
  ClinicalGovernanceBanner,
  ClinicalTimestamp,
} from "ui/components";
import { resolveDisplayTimeZone } from "ui/clinical";
import {
  useAtlasDocumentCompletenessQuery,
  useAtlasDocumentSignatureEvidenceQuery,
  useAtlasDocumentsQuery,
  useFileEssentialDocumentMutation,
  type EssentialDocumentDescriptor,
} from "../../composables/useAtlasQueries";
import { useToastStore } from "../../stores/toasts.js";
import { formatClinicalStatus } from "../../utils/clinicalLabels";
import { pickFirstUuid } from "../../utils/uuidScope";
import AtlasFileDocumentDrawer from "./AtlasFileDocumentDrawer.vue";
import "../blueprint/productGovernancePanel.css";

const props = defineProps<{ studyKey: string; siteKey?: string | null }>();
const toasts = useToastStore();
const timezoneLabel = resolveDisplayTimeZone();

const studyKeyRef = computed(() => pickFirstUuid([props.studyKey]) || null);
const siteKeyRef = computed(() => pickFirstUuid([props.siteKey]) || null);
const documentsQuery = useAtlasDocumentsQuery(studyKeyRef, siteKeyRef);
const completenessQuery = useAtlasDocumentCompletenessQuery(
  studyKeyRef,
  siteKeyRef
);
const fileDocMutation = useFileEssentialDocumentMutation();
const selectedEvidenceDocId = ref<string | null>(null);
const signatureEvidenceQuery = useAtlasDocumentSignatureEvidenceQuery(
  selectedEvidenceDocId
);
const documents = computed<EssentialDocumentDescriptor[]>(
  () => documentsQuery.data.value ?? []
);
const completeness = computed(() => completenessQuery.data.value ?? null);
const signatureEvidence = computed(
  () => signatureEvidenceQuery.data.value ?? null
);
const canFile = computed(() => Boolean(studyKeyRef.value && siteKeyRef.value));
const fileGateReason = computed(() =>
  canFile.value
    ? ""
    : "Select both a canonical study and site key to file an Atlas essential document."
);
const bannerStatus = computed<"loading" | "ready" | "blocked">(() =>
  completenessQuery.isPending.value
    ? "loading"
    : completeness.value?.is_complete
      ? "ready"
      : "blocked"
);
const bannerLabel = computed(() => {
  const r = completeness.value;
  if (!r) return "Evaluating Completeness";
  return r.is_complete
    ? `Complete (${r.completeness_percentage}%)`
    : `${r.present_count}/${r.expected_count} Filed (${r.completeness_percentage}%)`;
});
const bannerSummary = computed(() => {
  const r = completeness.value;
  if (!r)
    return "Inspecting DIA Reference Model filing completeness in Cadence Atlas.";
  return r.missing_artifacts.length
    ? `Missing artifacts: ${r.missing_artifacts.join(", ")}.`
    : `All ${r.expected_count} expected DIA TMF artifacts are present (${r.taxonomy_edition}).`;
});

const documentColumns = [
  { key: "title", label: "Title", rowHeader: true },
  { key: "tmf_zone_code", label: "TMF Code" },
  { key: "version_index", label: "Version", align: "right" },
  { key: "status", label: "Status" },
  { key: "filed_at_utc", label: `Filed (${timezoneLabel})` },
  { key: "actions", label: "Evidence", sticky: "right" },
];

const fileDrawerOpen = ref(false);
const fileError = ref("");

async function submitDocument(payload: {
  tmfZoneCode: string;
  title: string;
  fileName: string;
  reasonForChange: string;
}) {
  if (!studyKeyRef.value || !siteKeyRef.value) return;
  fileError.value = "";
  try {
    const filed = await fileDocMutation.mutateAsync({
      studyKey: studyKeyRef.value,
      siteKey: siteKeyRef.value,
      tmfZoneCode: payload.tmfZoneCode,
      title: payload.title,
      fileName: payload.fileName,
      contentType: "application/pdf",
      contentBase64: btoa("Atlas essential document artifact"),
      reasonForChange: payload.reasonForChange,
      status: "APPROVED",
    });
    fileDrawerOpen.value = false;
    toasts.push({
      tone: "success",
      title: `Filed ${filed.title}`,
      message: `Recorded under TMF code ${filed.tmf_zone_code} (v${filed.version_index}).`,
    });
  } catch (err) {
    fileError.value =
      err instanceof Error ? err.message : "Unable to file essential document.";
    toasts.apiError("Essential document filing failed", err);
  }
}
</script>
