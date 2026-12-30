<template>
  <ClinicalSignatureModal
    ref="modalRef"
    id="signature-capture-modal"
    :is-open="isOpen"
    :attestation="effectiveAttestation"
    :busy="busy"
    :error="error"
    :fallback-focus="fallbackFocus"
    :require-totp="effectiveRequireTotp"
    backdrop-class="signature-capture-backdrop"
    :allow-legacy-identity-edit="!hasExplicitAttestation"
    :show-legacy-username="!hasExplicitAttestation"
    :show-legacy-role-select="!hasExplicitAttestation"
    @submit="handleSubmit"
    @cancel="cancel"
    @dismiss-error="error = ''"
    @unavailable-action="$emit('unavailable-action')"
  />
</template>

<script lang="ts">
import type { PropType } from "vue";
import type { Part11AttestationContext } from "ui/components";
import type { Part11SigningMeaning } from "ui/signing";

export type SignatureFallbackFocus =
  | string
  | HTMLElement
  | (() => HTMLElement | null)
  | Record<string, unknown>
  | undefined;

export type SignatureOnSignCallback = (
  sigToken: string,
  meaningCode: string,
  metadata: {
    signerName: string;
    signerRole: string;
    meaningOfSigning: string;
    signingReason: string;
    meaningLabel: string;
  }
) => unknown;

export const SHARED_SIGNATURE_MODAL_PROPS = {
  attestation: {
    type: Object as PropType<Part11AttestationContext | null>,
    default: null,
  },
  fallbackFocus: {
    type: [String, Object, Function] as PropType<SignatureFallbackFocus>,
    default: undefined,
  },
  username: { type: String, default: "" },
  signerName: { type: String, default: "" },
  signerRole: { type: String, default: "" },
  role: { type: String, default: "" },
  lockSignerRole: { type: Boolean, default: false },
  semanticAction: { type: String, default: "" },
  onSign: {
    type: Function as PropType<SignatureOnSignCallback | null>,
    default: null,
  },
  reasons: {
    type: Array as PropType<ReadonlyArray<
      string | Part11SigningMeaning
    > | null>,
    default: null,
  },
  requireTotp: {
    type: Boolean as PropType<boolean | null>,
    default: null,
  },
};
</script>

<script setup lang="ts">
import { computed, inject, ref, watch } from "vue";
import {
  ClinicalSignatureModal,
  type ClinicalSignatureSubmitPayload,
} from "ui/components";
import {
  DEFAULT_PART11_SIGNING_MEANINGS,
  deriveSignerRoleFromClaims,
  normalizeSigningMeanings,
  type CanonicalSignerRole,
} from "ui/signing";
import { useAuthStore } from "../../../stores/auth.js";
import {
  formatStepUpSignatureError,
  isProductionStepUpMfaRequired,
} from "../signatureAssurance.js";

interface SignatureServiceLike {
  verifySignature: (payload: {
    username: string;
    password: string;
    totp: string | null;
    action: string;
    semanticAction?: string;
  }) => Promise<{ sig_token: string }>;
  signDocument: (
    documentId: string,
    body: { signingReason: string },
    options: { changeReason: string; sigToken: string }
  ) => Promise<unknown>;
}
interface ExposedSignatureModalInstance {
  password: string;
  totp: string;
  legacySignerName: string;
  selectedRole: string;
  selectedMeaningCode: string;
  needsPasswordReentry: boolean;
}
interface SignoffOutcomeLike {
  error?: unknown;
  persisted?: boolean;
  kind?: string;
  status?: string;
  message?: unknown;
}
interface SignatureErrorLike {
  message?: string;
  response?: {
    status?: number;
    data?: {
      detail?: string;
    };
  };
}

const LEGACY_ECONSENT_MEANINGS = [
  { code: "I agree to participate", label: "I agree to participate" },
  {
    code: "Investigator Certification",
    label: "Investigator Certification",
  },
  {
    code: "I have read, understood, and agree to participate in this research study",
    label:
      "I have read, understood, and agree to participate in this research study",
  },
  ...DEFAULT_PART11_SIGNING_MEANINGS,
];

interface SignatureCaptureModalProps {
  isOpen: boolean;
  actionUrl: string;
  attestation?: Part11AttestationContext | null;
  fallbackFocus?: SignatureFallbackFocus;
  username?: string;
  signerName?: string;
  signerRole?: string;
  role?: string;
  lockSignerRole?: boolean;
  semanticAction?: string;
  onSign?: SignatureOnSignCallback | null;
  reasons?: ReadonlyArray<string | Part11SigningMeaning> | null;
  requireTotp?: boolean | null;
}

const props = withDefaults(defineProps<SignatureCaptureModalProps>(), {
  attestation: null,
  fallbackFocus: undefined,
  username: "",
  signerName: "",
  signerRole: "",
  role: "",
  lockSignerRole: false,
  semanticAction: "",
  onSign: null,
  reasons: null,
  requireTotp: null,
});

const emit = defineEmits<{
  cancel: [];
  success: [result: unknown];
  error: [err: unknown];
  "unavailable-action": [];
}>();

const modalRef = ref<ExposedSignatureModalInstance | null>(null);
const busy = ref(false);
const error = ref("");
const warnedLegacyDeprecation = ref(false);

const signatureService = inject<SignatureServiceLike | null>(
  "signatureService",
  null
);

const hasExplicitAttestation = computed(() =>
  Boolean(
    props.attestation &&
    props.attestation.recordTitle &&
    props.attestation.recordVersion
  )
);

const effectiveRequireTotp = computed(() =>
  typeof props.requireTotp === "boolean"
    ? props.requireTotp
    : isProductionStepUpMfaRequired()
);

function resolveDefaultSignerRole(): CanonicalSignerRole {
  const explicit = props.signerRole || props.role;
  if (explicit) {
    return explicit as CanonicalSignerRole;
  }
  try {
    const authStore = useAuthStore() as {
      rawRoles?: unknown[];
      roles?: unknown[];
      user?: { username?: string; roles?: unknown[] } | null;
    };
    const roles = [
      ...(Array.isArray(authStore.rawRoles) ? authStore.rawRoles : []),
      ...(Array.isArray(authStore.roles) ? authStore.roles : []),
      ...(Array.isArray(authStore.user?.roles) ? authStore.user.roles : []),
    ];
    return deriveSignerRoleFromClaims(
      {
        username: authStore.user?.username || props.username || "",
        roles,
      },
      "Subject"
    ) as CanonicalSignerRole;
  } catch {
    return deriveSignerRoleFromClaims(
      { username: props.username || "", roles: [] },
      "Subject"
    ) as CanonicalSignerRole;
  }
}

const effectiveAttestation = computed<Part11AttestationContext>(() => {
  if (props.attestation) {
    return props.attestation;
  }
  const meaningOptions =
    Array.isArray(props.reasons) && props.reasons.length > 0
      ? normalizeSigningMeanings(props.reasons)
      : LEGACY_ECONSENT_MEANINGS;
  return {
    recordTitle: "Regulated Clinical Record",
    recordType: "21 CFR Part 11 Signature",
    recordVersion: "Current Revision",
    authenticatedSigner: {
      fullName: props.signerName || props.username || "",
      username: props.username || "",
    },
    verifiedRole: resolveDefaultSignerRole(),
    allowRoleSelection: !props.lockSignerRole,
    meaningOptions,
  };
});

watch(
  () => props.isOpen,
  (open) => {
    if (open) {
      busy.value = false;
      error.value = "";
      if (!hasExplicitAttestation.value && !warnedLegacyDeprecation.value) {
        warnedLegacyDeprecation.value = true;
        console.warn(
          "[SignatureCaptureModal] Deprecated loose props used without structured `attestation: Part11AttestationContext`. Migrate to `ClinicalSignatureModal` or pass `:attestation`."
        );
      }
    }
  },
  { immediate: true }
);

function cancel() {
  error.value = "";
  busy.value = false;
  emit("cancel");
}

function isFailedSignoffOutcome(result: unknown): boolean {
  if (result === false) return true;
  if (!result || typeof result !== "object") return false;
  const outcome = result as SignoffOutcomeLike;
  if (outcome.error || outcome.persisted === false) return true;
  if (
    typeof outcome.kind === "string" &&
    outcome.kind !== "signed" &&
    outcome.kind !== "saved"
  ) {
    return true;
  }
  if (
    typeof outcome.status === "string" &&
    ["FAILED", "ERROR", "REJECTED", "DENIED"].includes(
      outcome.status.toUpperCase()
    )
  ) {
    return true;
  }
  return false;
}

function formatSignatureError(err: unknown): string {
  const typedErr = (err ?? {}) as SignatureErrorLike;
  const errMessage =
    typeof typedErr.message === "string" ? typedErr.message : "";
  const errResponse = typedErr.response ?? {};
  const errDetail =
    typeof errResponse.data?.detail === "string" ? errResponse.data.detail : "";

  const stepUpMessage = formatStepUpSignatureError(errResponse);
  if (stepUpMessage) return stepUpMessage;
  if (
    errMessage.includes("ROLE_INSUFFICIENT") ||
    errDetail === "ROLE_INSUFFICIENT"
  ) {
    return "Forbidden: Your role does not possess permissions to sign documents.";
  }
  if (
    errMessage.includes("REAUTHENTICATION_REQUIRED") ||
    errDetail === "REAUTHENTICATION_REQUIRED" ||
    errMessage.includes("expired") ||
    errDetail.includes("expired")
  ) {
    return "Identity verification expired or invalid. Please try again.";
  }
  if (
    errMessage.includes("Invalid credentials") ||
    errDetail === "Invalid credentials" ||
    errMessage.includes("401") ||
    errResponse.status === 401
  ) {
    return "Identity verification failed: Invalid credentials.";
  }
  if (errDetail) return `Signing failed: ${errDetail}`;
  if (errMessage) return `Signing failed: ${errMessage}`;
  return "An unexpected error occurred during digital signing.";
}

async function handleSubmit(payload: ClinicalSignatureSubmitPayload) {
  error.value = "";
  busy.value = true;

  try {
    if (!signatureService) {
      throw new Error("No decoupled signature service is provided.");
    }

    const reauthRes = await signatureService.verifySignature({
      username: payload.username,
      password: payload.password,
      totp: payload.totp,
      action: props.actionUrl,
      semanticAction:
        props.semanticAction ||
        (props.actionUrl.includes("capture-consent")
          ? "econsent.consent.capture"
          : undefined),
    });

    const sigToken = reauthRes.sig_token;
    let signoffResult: unknown;
    const metadata = {
      signerName: payload.signerName,
      signerRole: payload.signerRole,
      meaningOfSigning: payload.meaningCode,
      signingReason: payload.meaningCode,
      meaningLabel: payload.meaningLabel,
    };

    if (props.onSign) {
      signoffResult = await props.onSign(
        sigToken,
        payload.meaningCode,
        metadata
      );
      if (isFailedSignoffOutcome(signoffResult)) {
        const outcome = (signoffResult ?? {}) as SignoffOutcomeLike;
        const failureMsg =
          outcome.message ||
          outcome.error ||
          "Signature action could not be completed.";
        throw new Error(String(failureMsg));
      }
    } else {
      const docIdMatch = props.actionUrl.match(
        /\/documents\/([^/]+)\/sign-off/
      );
      if (!docIdMatch) {
        throw new Error("Unable to extract document ID from action URL.");
      }
      const documentId = docIdMatch[1];
      signoffResult = await signatureService.signDocument(
        documentId,
        { signingReason: payload.meaningCode },
        {
          changeReason: `Part 11 Document Sign-off: Reason - ${payload.meaningCode}`,
          sigToken,
        }
      );
    }

    emit("success", signoffResult);
  } catch (err: unknown) {
    console.error("Signature verification / sign-off error:", err);
    error.value = formatSignatureError(err);
    emit("error", err);
  } finally {
    busy.value = false;
  }
}

const bindModalField = (field: keyof ExposedSignatureModalInstance) =>
  computed({
    get: () => String(modalRef.value?.[field] ?? ""),
    set: (val: string) => {
      if (modalRef.value)
        (modalRef.value as Record<string, unknown>)[field] = val;
    },
  });

const password = bindModalField("password");
const totp = bindModalField("totp");
const signerNameVal = bindModalField("legacySignerName");
const signerRoleVal = bindModalField("selectedRole");
const signingReason = bindModalField("selectedMeaningCode");
const needsPasswordReentry = computed(() =>
  Boolean(modalRef.value?.needsPasswordReentry)
);

defineExpose({
  password,
  totp,
  signerNameVal,
  signerRoleVal,
  signingReason,
  needsPasswordReentry,
});
</script>
