<script setup lang="ts">
import { computed, useId } from "vue";

import ClinicalModal from "../components/clinical/ClinicalModal.vue";
import type { SignatureIntent, SignatureState } from "../workflows";
import ClinicalTextField from "./ClinicalTextField.vue";
import type { ClinicalProduct } from "./contracts";

const props = defineProps<{
  open: boolean;
  intent: SignatureIntent;
  state: SignatureState;
  changeReason?: string;
  requireChangeReason?: boolean;
  canSign: boolean;
  product?: ClinicalProduct;
}>();
const emit = defineEmits<{
  close: [];
  begin: [];
  sign: [];
  "update:changeReason": [value: string];
}>();
defineSlots<{ challenge?(props: { sign: () => void }): unknown }>();

const reasonId = useId();
const intentToDisplay = computed(() => {
  const state = props.state;
  if (state.status === "attested") return state.receipt.intent;
  return "intent" in state ? state.intent : props.intent;
});
const canBegin = computed(
  () =>
    props.canSign &&
    (!props.requireChangeReason || Boolean(props.changeReason?.trim()))
);

function sign() {
  if (props.canSign && props.state.status === "challenging") emit("sign");
}
</script>

<template>
  <ClinicalModal
    :open="open"
    :dismissible="state.status !== 'signing'"
    :show-footer="false"
    title="Sign clinical record"
    @close="emit('close')"
  >
    <dl class="signature-summary">
      <dt>Record</dt>
      <dd>{{ intentToDisplay.recordLabel }}</dd>
      <dt>Revision</dt>
      <dd>{{ intentToDisplay.revision }}</dd>
      <dt>Signing meaning</dt>
      <dd>{{ intentToDisplay.meaning }}</dd>
      <dt>Signer</dt>
      <dd>{{ intentToDisplay.signerName }}</dd>
    </dl>

    <template v-if="state.status === 'idle'">
      <ClinicalTextField
        v-if="requireChangeReason"
        :id="reasonId"
        label="Reason for the change"
        :model-value="changeReason ?? ''"
        required
        @update:model-value="emit('update:changeReason', $event)"
      />
      <div role="status" aria-live="polite" aria-atomic="true">
        <p v-if="!canSign">Signing is unavailable for this record.</p>
      </div>
      <button
        type="button"
        class="signature-action"
        :data-product="product"
        :disabled="!canBegin"
        @click="emit('begin')"
      >
        Verify identity
      </button>
    </template>
    <slot
      v-else-if="state.status === 'challenging'"
      name="challenge"
      :sign="sign"
    >
      <p role="status">Identity verification is unavailable.</p>
    </slot>
    <div role="status" aria-live="polite" aria-atomic="true">
      <p v-if="state.status === 'signing'">Recording signature…</p>
      <p v-else-if="state.status === 'attested'">
        Signed at
        <time :datetime="state.receipt.signedAt">{{
          state.receipt.signedAt
        }}</time>
      </p>
    </div>
    <div role="alert" aria-live="assertive" aria-atomic="true">
      <p v-if="state.status === 'rejected'">
        {{ state.message }}
      </p>
      <p v-else-if="state.status === 'expired'">
        Identity verification expired. Close this dialog to try again.
      </p>
    </div>
  </ClinicalModal>
</template>

<style scoped>
.signature-summary {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  gap: 8px 16px;
  font-variant-numeric: var(--semantic-font-variant-numeric-tabular);
}

.signature-summary dt {
  font-weight: 600;
}

.signature-summary dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.signature-action {
  min-height: var(--semantic-control-target-min);
  padding: 8px 16px;
  background: var(--clinical-action-background, var(--color-cadence-core));
  color: var(--semantic-color-cadence-action-text);
  border: 1px solid transparent;
  border-radius: var(--semantic-radius-sm);
  font: inherit;
}

.signature-action[data-product="blueprint"] {
  --clinical-action-background: var(--color-cadence-blueprint);
}

.signature-action[data-product="folio"] {
  --clinical-action-background: var(--color-cadence-folio);
}

.signature-action[data-product="atlas"] {
  --clinical-action-background: var(--color-cadence-atlas);
}

.signature-action[data-product="beacon"] {
  --clinical-action-background: var(--color-cadence-beacon);
}

.signature-action[data-product="assure"] {
  --clinical-action-background: var(--color-cadence-assure);
}

.signature-action:disabled {
  background: var(--semantic-color-surface-muted);
  color: var(--semantic-color-text-muted);
  border-color: var(--semantic-color-border);
}

.signature-action:focus-visible {
  outline: 2px solid var(--semantic-color-primary);
  outline-offset: 2px;
}
</style>
