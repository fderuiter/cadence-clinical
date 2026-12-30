<template>
  <section
    id="study-exports-section"
    class="study-exports"
    aria-labelledby="study-exports-title"
    :aria-busy="studyLoading || streaming"
  >
    <header class="study-exports-header">
      <h2 id="study-exports-title" tabindex="-1">Exports</h2>
      <p class="study-exports-subtitle">
        Stream reproducible clinical snapshots in CSV, CDISC ODM v1.3.2 XML,
        CDISC Dataset-JSON, SAS/R statistical bundles, or regulatory Study
        Archive ZIPs.
      </p>
    </header>

    <p v-if="studyLoading" class="status-line" role="status">
      Looking up {{ studyCode }}…
    </p>
    <div
      v-else-if="studyError"
      id="study-exports-error"
      class="status-line error-banner"
      role="alert"
    >
      <p class="status-line">
        {{ studyCode }}'s exports couldn't be prepared.
        <button
          id="btn-retry-study-exports"
          type="button"
          class="btn btn-secondary"
          :disabled="studyLoading"
          @click="reloadStudy()"
        >
          Try again
        </button>
      </p>
      <SupportDetails :detail="studyError" />
    </div>
    <p v-else-if="!studyRef" id="study-exports-no-study" class="status-line">
      Study {{ studyCode }} wasn't found or isn't visible to your account, so
      snapshot exports cannot be streamed here.
    </p>

    <form
      v-else
      id="study-exports-form"
      class="exports-card"
      data-testid="study-exports-form"
      @submit.prevent="downloadSnapshot"
    >
      <div class="exports-grid">
        <div class="field-group">
          <label for="study-export-format">Export format</label>
          <select id="study-export-format" v-model="format">
            <option value="odm_xml">
              CDISC ODM v1.3.2 XML (MetaDataVersion + ClinicalData + Audit +
              Signatures)
            </option>
            <option value="dataset_json">
              CDISC Dataset-JSON v1.1 (Typed clinical item groups)
            </option>
            <option value="csv">
              CSV clinical dataset (Flat observation rows)
            </option>
            <option value="sas_bundle">
              SAS statistical bundle (.zip — CSV + Dataset-JSON + .sas syntax +
              manifest)
            </option>
            <option value="r_bundle">
              R statistical bundle (.zip — CSV + Dataset-JSON + .R syntax +
              manifest)
            </option>
            <option value="study_archive">
              Regulatory Study Archive (.zip — datasets + syntax + PDF/ODM
              casebooks + audit + manifest)
            </option>
          </select>
        </div>

        <div class="field-group">
          <label for="study-export-lock-filter">Lock filter</label>
          <select id="study-export-lock-filter" v-model="lockFilter">
            <option value="locked_only">Locked records only</option>
            <option value="frozen_or_locked">Frozen or locked records</option>
            <option value="all">All records (locked, frozen, and open)</option>
            <option value="unlocked_only">Unlocked records only</option>
          </select>
        </div>

        <div class="field-group">
          <label for="study-export-cut-preset">Snapshot cut</label>
          <select
            id="study-export-cut-preset"
            v-model="selectedPreset"
            @change="onPresetChange"
          >
            <option value="">Latest canonical truth (now)</option>
            <option
              v-for="lockOpt in lockTimestampOptions"
              :key="lockOpt.id"
              :value="lockOpt.lockedAt"
            >
              {{ lockOpt.label }}
            </option>
            <option value="__custom__">Custom ISO UTC timestamp…</option>
          </select>
        </div>

        <div class="field-group">
          <label for="study-export-as-of">As-of timestamp (ISO UTC)</label>
          <input
            id="study-export-as-of"
            v-model="asOf"
            type="text"
            autocomplete="off"
            placeholder="2026-06-01T12:00:00Z (optional)"
          />
        </div>

        <div class="field-group">
          <label for="study-export-valid-at">Valid-at cut (ISO UTC)</label>
          <input
            id="study-export-valid-at"
            v-model="validAt"
            type="text"
            autocomplete="off"
            placeholder="ISO UTC (optional)"
          />
        </div>

        <div class="field-group">
          <label for="study-export-known-at">Known-at cut (ISO UTC)</label>
          <input
            id="study-export-known-at"
            v-model="knownAt"
            type="text"
            autocomplete="off"
            placeholder="ISO UTC (optional)"
          />
        </div>
      </div>

      <p class="privacy-note">
        Direct participant identifiers stay protected; unauthorized sites and
        enrollments collapse into one hidden-scope indicator without record
        counts, while blinded treatment values stay <code>masked</code> in place
        without observation handles.
      </p>

      <div class="exports-actions">
        <button
          id="btn-stream-study-export"
          type="submit"
          class="btn btn-primary"
          :disabled="streaming"
        >
          {{ streaming ? "Streaming snapshot…" : "Stream snapshot export" }}
        </button>
      </div>

      <div
        v-if="outcome"
        id="study-exports-outcome"
        :class="[
          'status-line',
          'export-outcome-banner',
          outcome.kind === 'ok' ? 'ok-banner' : 'error-banner',
        ]"
        :role="outcome.kind === 'ok' ? 'status' : 'alert'"
        aria-live="polite"
      >
        <p class="outcome-summary">
          {{ outcome.message }}
          <code
            v-if="outcome.sha256"
            class="digest-code"
            data-testid="study-exports-sha256"
          >
            SHA-256: {{ outcome.sha256 }}
          </code>
          <span
            v-if="outcome.generatedAt"
            class="generated-at-meta"
            data-testid="study-exports-generated-at"
          >
            Generated at {{ outcome.generatedAt }}
          </span>
          <code
            v-if="outcome.exportVersionId"
            class="digest-code version-id-meta"
            data-testid="study-exports-version-id"
          >
            Export Version ID: {{ outcome.exportVersionId }}
          </code>
        </p>
        <div
          v-if="outcome.kind === 'ok' && outcome.exportVersionId"
          class="signature-download-row"
        >
          <button
            id="btn-download-export-signature"
            type="button"
            class="btn btn-secondary signature-download-btn"
            data-testid="btn-download-export-signature"
            :disabled="downloadingSignature"
            @click="downloadSignature"
          >
            {{
              downloadingSignature
                ? "Downloading signature…"
                : "Download signature (.sig.json)"
            }}
          </button>
          <span
            v-if="signatureFeedback"
            :class="[
              'signature-feedback',
              signatureFeedback.kind === 'error'
                ? 'signature-feedback-error'
                : '',
            ]"
            data-testid="study-exports-signature-feedback"
            role="status"
            aria-live="polite"
          >
            {{ signatureFeedback.message }}
          </span>
        </div>
      </div>
      <p
        v-if="outcome?.hidden?.moreExist"
        data-testid="study-exports-hidden-notice"
        class="status-line hidden-scope-notice"
        role="status"
      >
        Additional records exist outside your visible scope{{
          outcome.hidden.reasons.length > 0
            ? ` (${outcome.hidden.reasons.join(", ")})`
            : ""
        }}.
        <span data-testid="study-exports-hidden-scopes">
          Additional clinical scopes outside your access were excluded without
          count disclosure.
        </span>
      </p>
    </form>
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  kernelApi,
  triggerBrowserDownload,
  type KernelHiddenContent,
  type KernelLock,
  type KernelStudyExportQuery,
  type StudyExportFormat,
  type StudyExportLockFilter,
} from "../../api/kernelApi";
import { fetchStudyLocks } from "../../canvas/kernelLocks";
import { useKernelStudyRef } from "../../composables/useKernelStudyRef";
import SupportDetails from "./SupportDetails.vue";

const props = defineProps<{
  studyCode: string;
}>();

const knownLocks = ref<KernelLock[]>([]);

const format = ref<StudyExportFormat>("odm_xml");
const lockFilter = ref<StudyExportLockFilter>("locked_only");
const selectedPreset = ref("");
const asOf = ref("");
const validAt = ref("");
const knownAt = ref("");
const streaming = ref(false);
const downloadingSignature = ref(false);
const signatureFeedback = ref<{
  kind: "ok" | "error";
  message: string;
} | null>(null);
const outcome = ref<{
  kind: "ok" | "error";
  message: string;
  sha256?: string | null;
  generatedAt?: string | null;
  exportVersionId?: string | null;
  hidden?: KernelHiddenContent;
} | null>(null);

const {
  studyRef,
  studyLoading,
  studyError,
  reload: reloadStudy,
} = useKernelStudyRef(() => props.studyCode, {
  onReset: () => {
    knownLocks.value = [];
    outcome.value = null;
    signatureFeedback.value = null;
  },
  onResolved: async (resolved, { isCurrent }) => {
    const locks = await fetchStudyLocks(resolved).catch(() => []);
    if (isCurrent()) {
      knownLocks.value = locks;
    }
  },
});

const lockTimestampOptions = computed(() =>
  knownLocks.value
    .filter((l) => !l.masked && l.locked_at && l.kind && l.scope_kind)
    .map((l, idx) => ({
      id: l.ref ?? `lock-${idx}`,
      lockedAt: l.locked_at as string,
      label: `${l.kind} (${l.scope_kind}) at ${l.locked_at}${l.released ? " [released]" : ""}`,
    }))
);

function onPresetChange() {
  if (selectedPreset.value && selectedPreset.value !== "__custom__") {
    asOf.value = selectedPreset.value;
  } else if (!selectedPreset.value) {
    asOf.value = "";
  }
}

async function downloadSnapshot() {
  if (!studyRef.value || streaming.value) return;
  streaming.value = true;
  outcome.value = null;
  signatureFeedback.value = null;
  try {
    const query: KernelStudyExportQuery = {
      studyRef: studyRef.value,
      format: format.value,
      lockFilter: lockFilter.value,
      asOf: asOf.value.trim() || undefined,
    };
    if (validAt.value.trim()) {
      query.validAt = validAt.value.trim();
    }
    if (knownAt.value.trim()) {
      query.knownAt = knownAt.value.trim();
    }
    const result = await kernelApi.streamStudyExport(query);
    triggerBrowserDownload(result.blob, result.filename);
    outcome.value = {
      kind: "ok",
      message: `Streamed ${result.filename} (${result.blob.size} bytes).`,
      sha256: result.contentSha256,
      generatedAt: result.generatedAt ?? null,
      exportVersionId: result.exportVersionId ?? null,
      hidden:
        result.hidden ??
        (result.hiddenScopes
          ? {
              moreExist: result.hiddenScopes.moreExist,
              reasons: result.hiddenScopes.reasons,
            }
          : undefined),
    };
  } catch (err) {
    outcome.value = {
      kind: "error",
      message: err instanceof Error ? err.message : String(err),
    };
  } finally {
    streaming.value = false;
  }
}

async function downloadSignature() {
  const versionId = outcome.value?.exportVersionId?.trim();
  if (!studyRef.value || !versionId || downloadingSignature.value) return;
  downloadingSignature.value = true;
  signatureFeedback.value = null;
  try {
    const sidecar = await kernelApi.downloadStudyExportSignature(
      studyRef.value,
      versionId
    );
    const filename = sidecar.filename || `export-${versionId}.sig.json`;
    triggerBrowserDownload(sidecar.blob, filename);
    signatureFeedback.value = {
      kind: "ok",
      message: `Downloaded ${filename}.`,
    };
  } catch (err) {
    signatureFeedback.value = {
      kind: "error",
      message: err instanceof Error ? err.message : String(err),
    };
  } finally {
    downloadingSignature.value = false;
  }
}
</script>

<style scoped src="./ExportsSection.css"></style>

<style scoped src="./canvasBanners.css"></style>
