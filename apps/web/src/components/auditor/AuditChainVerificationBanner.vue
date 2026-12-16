<template>
  <section
    class="chain-card"
    :class="{
      'chain-card--tampered': isTampered,
      'chain-card--uninitialized': isUninitialized,
    }"
    aria-label="GxP Audit Chain Verification"
  >
    <div class="chain-card__header">
      <div class="chain-card__header-text">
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
            <span v-if="tamperedSchemas.length > 0">
              in schema{{ tamperedSchemas.length > 1 ? "s" : "" }}
              <code>{{
                tamperedSchemas.map((s) => s.schema_name).join(", ")
              }}</code>
            </span>
            <span v-if="integrity?.broken_at_sequence">
              at Sequence #{{ integrity.broken_at_sequence.toLocaleString() }}
            </span>
            ·
            {{
              integrity?.failure_reason ||
              tamperedSchemas[0]?.failure_reason ||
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

        <div
          v-else-if="integrity?.verified === true"
          class="chain-card__status"
        >
          <span class="chain-card__icon chain-card__icon--verified">
            <ClinicalIcon name="shield-check" :size="18" />
          </span>
          <div class="chain-card__summary">
            <strong class="chain-card__intact-label">Chain Intact</strong> —
            <span class="tabular-nums">{{
              (integrity.verified_count ?? 0).toLocaleString()
            }}</span>
            entries verified<template v-if="schemaResults.length > 0">
              across {{ schemaResults.length }}
              {{ schemaResults.length === 1 ? "schema" : "schemas" }}</template
            >
            · Kernel Seal
            <span class="tabular-nums"
              >#{{
                (integrity.latest_seal_sequence ?? 0).toLocaleString()
              }}</span
            >
            · Merkle Root
            <code class="chain-card__root">{{
              formatMerkleRoot(integrity.merkle_root_sha256)
            }}</code>
            · Verified
            <span class="tabular-nums">{{
              formatVerifiedAt(integrity.verified_at_utc)
            }}</span>
          </div>
        </div>

        <div
          v-else
          class="chain-card__status chain-card__status--uninitialized"
          role="status"
        >
          <span class="chain-card__icon chain-card__icon--muted">
            <ClinicalIcon name="alert-circle" :size="18" />
          </span>
          <div>
            <strong>Verification Unavailable</strong> — Unable to confirm
            PostgreSQL Merkle ledger state. Click Verify Ledger Chain to retry.
          </div>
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

    <!-- Per-Schema Verification Table -->
    <div v-if="schemaResults.length > 0" class="chain-schema-table-wrap">
      <ClinicalDataTable
        :columns="schemaColumns"
        :data="schemaResults"
        row-key="schema_name"
        title="Per-Schema Audit Chain Verification"
        hide-header
        empty-message="No schema verification results available."
      >
        <template #cell-schema_name="{ row: schema }">
          <span class="chain-schema-table__schema">{{
            schema.schema_name
          }}</span>
        </template>
        <template #cell-verified_count="{ row: schema }">
          <span class="chain-schema-table__num tabular-nums">{{
            (schema.verified_count ?? 0).toLocaleString()
          }}</span>
        </template>
        <template #cell-schema_merkle_root_sha256="{ row: schema }">
          <span class="chain-schema-table__hash">{{
            formatMerkleRoot(schema.schema_merkle_root_sha256)
          }}</span>
        </template>
        <template #cell-status="{ row: schema }">
          <span
            v-if="isSchemaTampered(schema)"
            class="chain-schema-table__status--tampered"
          >
            Tampered
          </span>
          <span
            v-else-if="schema.status === 'uninitialized_empty'"
            class="chain-schema-table__status--empty"
          >
            Empty
          </span>
          <span v-else class="chain-schema-table__status--verified">
            Verified
          </span>
        </template>
      </ClinicalDataTable>
      <div
        v-for="schema in tamperedSchemas"
        :key="`diag-${schema.schema_name}`"
        class="chain-schema-table__diagnostic"
        role="alert"
      >
        <strong>{{ schema.schema_name }} tamper diagnostic:</strong>
        {{
          schema.failure_reason ||
          "Hash-chain discrepancy detected in persisted audit ledger."
        }}
      </div>
    </div>
  </section>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ClinicalDataTable, ClinicalIcon } from "ui/components";
import type {
  ExecutionIntegrityResult,
  SchemaAuditVerificationResult,
} from "../../composables/useAuditorQueries";

const schemaColumns = [
  { key: "schema_name", label: "Schema", sortable: true },
  {
    key: "verified_count",
    label: "Verified Entries",
    sortable: true,
    align: "right" as const,
  },
  { key: "schema_merkle_root_sha256", label: "Merkle Root", sortable: false },
  { key: "status", label: "Status", sortable: true },
];

const props = defineProps<{
  integrity: ExecutionIntegrityResult | null;
  loading: boolean;
}>();

defineEmits<{
  verify: [];
}>();

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const schemaResults = computed<SchemaAuditVerificationResult[]>(
  () => props.integrity?.schema_results ?? []
);

function isSchemaTampered(schema: SchemaAuditVerificationResult): boolean {
  if (schema.status === "tampered") return true;
  return schema.verified === false && schema.status !== "uninitialized_empty";
}

const tamperedSchemas = computed(() =>
  schemaResults.value.filter(isSchemaTampered)
);

const isUninitialized = computed(
  () =>
    props.integrity?.status === "uninitialized_empty" &&
    tamperedSchemas.value.length === 0
);

const isTampered = computed(() => {
  if (tamperedSchemas.value.length > 0) return true;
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
