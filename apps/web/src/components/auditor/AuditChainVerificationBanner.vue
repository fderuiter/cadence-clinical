<template>
  <div
    class="chain-card"
    :class="{
      'chain-card--tampered': isTampered,
      'chain-card--uninitialized': isUninitialized,
    }"
  >
    <div class="chain-card__eyebrow">GXP AUDIT CHAIN VERIFICATION</div>

    <div v-if="loading" class="chain-card__status">
      <div class="spinner" />
      <span>Verifying PostgreSQL Merkle ledger and Kernel seals...</span>
    </div>

    <div
      v-else-if="isTampered"
      class="chain-card__status chain-card__status--tampered"
      role="alert"
    >
      <span class="chain-card__icon chain-card__icon--tampered">
        <ClinicalIcon name="alert-triangle" :size="18" />
      </span>
      <div>
        <strong>TAMPER DETECTED — Audit Chain Integrity Failure</strong>
        <span v-if="integrity?.broken_at_sequence">
          at Sequence #{{ integrity.broken_at_sequence.toLocaleString() }}
        </span>
        ·
        {{
          integrity?.failure_reason ||
          integrity?.message ||
          "Sequential block hash mismatch detected in PostgreSQL audit log."
        }}
      </div>
    </div>

    <div
      v-else-if="isUninitialized"
      class="chain-card__status chain-card__status--uninitialized"
      role="status"
    >
      <span class="chain-card__icon chain-card__icon--muted">
        <ClinicalIcon name="alert-circle" :size="18" />
      </span>
      <div>
        <strong>Chain Uninitialized</strong> — 0 persisted PostgreSQL audit
        entries found. Empty ledgers are never reported as verified.
      </div>
    </div>

    <div v-else class="chain-card__status">
      <span class="chain-card__icon chain-card__icon--verified">
        <ClinicalIcon name="shield-check" :size="18" />
      </span>
      <div class="chain-card__summary">
        <strong>Chain Intact</strong> —
        <span class="tabular-nums">{{
          (integrity?.verified_count ?? 0).toLocaleString()
        }}</span>
        PostgreSQL entries verified against Kernel Seal
        <span class="tabular-nums"
          >#{{ (integrity?.latest_seal_sequence ?? 0).toLocaleString() }}</span
        >
        · Merkle Root
        <code class="chain-card__root">{{
          formatMerkleRoot(integrity?.merkle_root_sha256)
        }}</code>
        · Verified
        <span class="tabular-nums">{{
          formatVerifiedAt(integrity?.verified_at_utc)
        }}</span>
      </div>
    </div>

    <div class="chain-card__actions">
      <button
        type="button"
        class="chain-card__verify-btn"
        :disabled="loading"
        @click="$emit('verify')"
      >
        {{ loading ? "Verifying Ledger Chain..." : "Verify Ledger Chain" }}
      </button>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ClinicalIcon } from "ui";
import type { ExecutionIntegrityResult } from "../../composables/useAuditorQueries";

const props = defineProps<{
  integrity: ExecutionIntegrityResult | null;
  loading: boolean;
}>();

defineEmits<{
  verify: [];
}>();

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const isUninitialized = computed(
  () => props.integrity?.status === "uninitialized_empty"
);

const isTampered = computed(() => {
  const data = props.integrity;
  if (!data) return false;
  if (data.status === "tampered") return true;
  return data.verified === false && data.status !== "uninitialized_empty";
});

function formatMerkleRoot(hash?: string): string {
  if (!hash || hash.length < 12) return "uninitialized";
  return `${hash.slice(0, 6)}...${hash.slice(-4)}`;
}

function formatVerifiedAt(iso?: string): string {
  if (!iso) return `— (${localTimeZone})`;
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return `${iso} (${localTimeZone})`;
  const utc = parsed.toISOString().replace("T", " ").slice(0, 16) + " UTC";
  return `${utc} (${localTimeZone})`;
}
</script>
