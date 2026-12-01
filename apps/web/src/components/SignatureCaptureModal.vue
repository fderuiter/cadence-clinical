<template>
  <SignatureCaptureModal
    ref="innerRef"
    v-bind="props"
    @cancel="$emit('cancel', $event)"
    @success="$emit('success', $event)"
    @error="$emit('error', $event)"
    @update:meaning="$emit('update:meaning', $event)"
  />
</template>

<script setup>
import { ref, computed, provide } from "vue";
import SignatureCaptureModal, {
  SHARED_SIGNATURE_MODAL_PROPS,
} from "../features/signatures/components/SignatureCaptureModal.vue";
import { requestStepUpSignature } from "../api/signatureVerification";

const props = defineProps({
  ...SHARED_SIGNATURE_MODAL_PROPS,
  isOpen: {
    type: Boolean,
    default: false,
  },
  actionUrl: {
    type: String,
    default: "",
  },
});

// Provide a lightweight step-up service by default; lazy-load etmfService only when callers omit `onSign`.
provide("signatureService", {
  verifySignature(payload) {
    return requestStepUpSignature(payload);
  },
  async signDocument(documentId, payload, options) {
    const { etmfService } = await import("../api/etmf");
    return etmfService.signDocument(documentId, payload, options);
  },
});

const innerRef = ref(null);

defineEmits(["cancel", "success", "error", "update:meaning"]);

// Proxy exposed properties for testing backward compatibility
const password = computed({
  get: () => innerRef.value?.password || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.password = val;
    }
  },
});

const totp = computed({
  get: () => innerRef.value?.totp || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.totp = val;
    }
  },
});

const signerNameProxy = computed({
  get: () => innerRef.value?.signerNameVal || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.signerNameVal = val;
    }
  },
});

const signerRoleProxy = computed({
  get: () => innerRef.value?.signerRoleVal || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.signerRoleVal = val;
    }
  },
});

const meaningOfSigning = computed({
  get: () => innerRef.value?.meaningOfSigning || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.meaningOfSigning = val;
    }
  },
});

const changeReason = computed({
  get: () => innerRef.value?.changeReason || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.changeReason = val;
    }
  },
});

const signingReason = computed({
  get: () => innerRef.value?.changeReason || "",
  set: (val) => {
    if (innerRef.value) {
      innerRef.value.changeReason = val;
    }
  },
});

const needsPasswordReentry = computed(() =>
  Boolean(innerRef.value?.needsPasswordReentry)
);

defineExpose({
  password,
  totp,
  signerName: signerNameProxy,
  signerRole: signerRoleProxy,
  meaningOfSigning,
  changeReason,
  signingReason,
  needsPasswordReentry,
});
</script>
