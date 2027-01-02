<template>
  <section
    class="provenance-verify-result"
    :class="{
      'provenance-verify-result--valid': result.is_valid,
      'provenance-verify-result--invalid': !result.is_valid,
    }"
    aria-live="polite"
    data-testid="checkpoint-verify-result"
  >
    <div class="provenance-verify-result__heading">
      <ClinicalIcon
        :name="result.is_valid ? 'shield-check' : 'alert-triangle'"
        :size="18"
      />
      <strong>
        {{
          result.is_valid
            ? "Cryptographic Verification Passed"
            : "Cryptographic Verification Failed"
        }}
      </strong>
    </div>

    <div
      class="provenance-trust-scope"
      :class="
        isHostKeyVerified
          ? 'provenance-trust-scope--host'
          : 'provenance-trust-scope--caller'
      "
      data-testid="checkpoint-trust-scope"
    >
      <template v-if="isHostKeyVerified">
        <strong>Trust Scope: Host Configured Key</strong>
        (<code>{{ VERIFICATION_SCOPE_HOST }}</code
        >) — Verified against this platform's configured checkpoint trust store.
      </template>
      <template v-else>
        <strong>Trust Scope: Caller-Supplied Key Only</strong>
        (<code>{{ result.verification_scope }}</code
        >) —
        {{
          result.is_valid
            ? "Mathematically consistent with the supplied public PEM key only. Not attested against the platform host key."
            : "Not verified against the platform host key."
        }}
      </template>
    </div>

    <dl class="provenance-detail-list">
      <div class="provenance-detail-row">
        <dt>Verified Entries</dt>
        <dd class="tabular-nums">
          {{ Number(result.verified_entry_count ?? 0).toLocaleString() }}
        </dd>
      </div>
      <div class="provenance-detail-row">
        <dt>Verified Against Host Key</dt>
        <dd>{{ result.verified_against_host_key ? "Yes" : "No" }}</dd>
      </div>
      <div
        v-if="result.failed_at_sequence !== null"
        class="provenance-detail-row"
      >
        <dt>Failed at Sequence</dt>
        <dd class="tabular-nums">
          #{{ Number(result.failed_at_sequence).toLocaleString() }}
        </dd>
      </div>
      <div v-if="result.failure_code" class="provenance-detail-row">
        <dt>Failure Code</dt>
        <dd class="provenance-mono">{{ result.failure_code }}</dd>
      </div>
      <div v-if="result.failure_reason" class="provenance-detail-row">
        <dt>Diagnostic</dt>
        <dd>{{ result.failure_reason }}</dd>
      </div>
    </dl>
  </section>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ClinicalIcon } from "ui/components";
import {
  VERIFICATION_SCOPE_HOST,
  type KernelAuditCheckpointVerification,
} from "../../composables/useKernelProvenanceQueries";

const props = defineProps<{
  result: KernelAuditCheckpointVerification;
}>();

const isHostKeyVerified = computed(
  () =>
    props.result.verification_scope === VERIFICATION_SCOPE_HOST &&
    props.result.verified_against_host_key === true
);
</script>
