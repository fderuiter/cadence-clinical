<template>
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
        @click="$emit('download-signature')"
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
          signatureFeedback.kind === 'error' ? 'signature-feedback-error' : '',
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
      Additional clinical scopes outside your access were excluded without count
      disclosure.
    </span>
  </p>
</template>

<script setup lang="ts">
export interface ExportOutcomeHiddenState {
  moreExist: boolean;
  reasons: string[];
}

export interface ExportOutcomeState {
  kind: "ok" | "error";
  message: string;
  sha256?: string | null;
  generatedAt?: string | null;
  exportVersionId?: string | null;
  hidden?: ExportOutcomeHiddenState;
}

export interface SignatureDownloadFeedback {
  kind: "ok" | "error";
  message: string;
}

defineProps<{
  outcome: ExportOutcomeState | null;
  downloadingSignature: boolean;
  signatureFeedback: SignatureDownloadFeedback | null;
}>();

defineEmits<{
  (e: "download-signature"): void;
}>();
</script>

<style scoped>
.export-outcome-banner {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.outcome-summary {
  margin: 0;
}

.digest-code {
  font-family: var(--semantic-font-mono);
}

.generated-at-meta,
.version-id-meta {
  margin-left: 8px;
  font-variant-numeric: tabular-nums;
}

.signature-download-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px;
}

.signature-download-btn {
  color: var(--semantic-color-text-dark);
  background: var(--semantic-color-surface);
  border: 1px solid var(--semantic-color-border-control);
}

.signature-feedback {
  font-size: 0.82rem;
  color: var(--semantic-color-text-dark);
}

.signature-feedback-error {
  color: var(--semantic-color-error-text-dark);
  font-weight: 600;
}

@media (pointer: coarse) {
  .signature-download-btn {
    min-height: 44px;
    padding: 8px 14px;
  }
}

.hidden-scope-notice {
  margin: 0;
  padding: 8px 12px;
  border-radius: 6px;
  border: 1px solid var(--semantic-color-border-muted);
  background: var(--semantic-color-surface);
  color: var(--semantic-color-text-body);
  font-size: 0.82rem;
}
</style>

<style scoped src="./canvasBanners.css"></style>
