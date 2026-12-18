<template>
  <ClinicalDrawer
    :model-value="Boolean(binder)"
    :teleport="false"
    panel-class="binder-drawer"
    :aria-label="
      binder ? `Binder Tamper Verification for ${binder.binder_code}` : ''
    "
    @close="emit('close')"
  >
    <template v-if="binder" #header>
      <div class="binder-drawer__header">
        <h2 class="binder-drawer__title">
          Binder Tamper Verification — {{ binder.binder_code }}
        </h2>
        <button
          type="button"
          class="binder-drawer__close"
          aria-label="Close tamper verification drawer"
          @click="emit('close')"
        >
          <ClinicalIcon name="x" :size="18" />
        </button>
      </div>
    </template>

    <div v-if="binder" class="binder-drawer__body">
      <div v-if="loading" class="binder-drawer__state">
        <div class="spinner" />
        <span>Recomputing PDF/A-2b SHA-256 and RFC 6962 Merkle proofs...</span>
      </div>

      <div v-else-if="errorMessage" class="binder-drawer__alert" role="alert">
        <strong>Verification Request Failed</strong>
        <p>{{ errorMessage }}</p>
      </div>

      <template v-else-if="verification">
        <div
          v-if="!verification.verified"
          class="binder-drawer__alert"
          role="alert"
        >
          <strong>TAMPER OR INTEGRITY FAILURE DETECTED</strong>
          <p>
            {{
              verification.failure_reason ||
              "Cryptographic verification failed for this inspection binder."
            }}
          </p>
        </div>

        <ul class="binder-drawer__checks">
          <li class="binder-drawer__check">
            <span
              class="binder-drawer__icon"
              :class="
                verification.pdf_sha256_valid
                  ? 'binder-drawer__icon--ok'
                  : 'binder-drawer__icon--fail'
              "
            >
              <ClinicalIcon
                :name="
                  verification.pdf_sha256_valid ? 'check' : 'alert-triangle'
                "
                :size="16"
              />
            </span>
            <span class="binder-drawer__check-text">
              PDF/A-2b Binary SHA-256 Match (1-byte tamper check)
            </span>
          </li>

          <li class="binder-drawer__check">
            <span
              class="binder-drawer__icon"
              :class="
                verification.signature_receipt_valid
                  ? 'binder-drawer__icon--ok'
                  : 'binder-drawer__icon--fail'
              "
            >
              <ClinicalIcon
                :name="
                  verification.signature_receipt_valid
                    ? 'check'
                    : 'alert-triangle'
                "
                :size="16"
              />
            </span>
            <span class="binder-drawer__check-text">
              21 CFR Part 11 Signature Receipt Valid ({{
                verification.signer_display_name
              }})
            </span>
          </li>

          <li class="binder-drawer__check">
            <span
              class="binder-drawer__icon"
              :class="
                verification.merkle_proofs_valid &&
                verification.kernel_seal_anchor_valid
                  ? 'binder-drawer__icon--ok'
                  : 'binder-drawer__icon--fail'
              "
            >
              <ClinicalIcon
                :name="
                  verification.merkle_proofs_valid &&
                  verification.kernel_seal_anchor_valid
                    ? 'check'
                    : 'alert-triangle'
                "
                :size="16"
              />
            </span>
            <span class="binder-drawer__check-text">
              Merkle Inclusion Proofs Anchored to Kernel Seal #{{
                verification.latest_kernel_seal_sequence.toLocaleString()
              }}
            </span>
          </li>

          <li class="binder-drawer__check">
            <span
              class="binder-drawer__icon"
              :class="
                verification.csa_manifest_valid
                  ? 'binder-drawer__icon--ok'
                  : 'binder-drawer__icon--fail'
              "
            >
              <ClinicalIcon
                :name="
                  verification.csa_manifest_valid ? 'check' : 'alert-triangle'
                "
                :size="16"
              />
            </span>
            <span class="binder-drawer__check-text">
              CSA / Lock Certificate Manifest Intact
            </span>
          </li>
        </ul>

        <div class="binder-drawer__meta">
          <div class="binder-drawer__meta-row">
            <span class="binder-drawer__meta-label">Expected SHA-256</span>
            <code class="binder-drawer__hash"
              >{{ verification.expected_pdf_sha256.slice(0, 16) }}...{{
                verification.expected_pdf_sha256.slice(-8)
              }}</code
            >
          </div>
          <div class="binder-drawer__meta-row">
            <span class="binder-drawer__meta-label">Verified At</span>
            <span class="binder-drawer__timestamp">{{
              verifiedTimestamp
            }}</span>
          </div>
        </div>
      </template>
    </div>

    <template v-if="binder" #footer>
      <div class="binder-drawer__footer">
        <button
          type="button"
          class="binder-drawer__download-btn"
          :disabled="loading || downloading || !verification?.verified"
          @click="emit('download', binder)"
        >
          <ClinicalIcon name="download" :size="16" />
          <span>{{
            downloading
              ? "Downloading PDF/A-2b..."
              : "Download Verified PDF/A-2b"
          }}</span>
        </button>
      </div>
    </template>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ClinicalDrawer, ClinicalIcon } from "ui/components";
import type {
  InspectionBinderSummary,
  InspectionBinderVerificationResult,
} from "../../composables/useAuditorQueries";
import "./auditorPortal.css";

const props = defineProps<{
  binder: InspectionBinderSummary | null;
  verification: InspectionBinderVerificationResult | null;
  loading: boolean;
  downloading: boolean;
  errorMessage?: string | null;
}>();

const emit = defineEmits<{
  (e: "close"): void;
  (e: "download", binder: InspectionBinderSummary): void;
}>();

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const verifiedTimestamp = computed(() => {
  const raw = props.verification?.verified_at_utc;
  if (!raw) return "—";
  const parsed = new Date(raw);
  if (Number.isNaN(parsed.getTime())) return raw;
  const utc = parsed.toISOString().replace("T", " ").slice(0, 16) + " UTC";
  return `${utc} (${localTimeZone})`;
});
</script>
