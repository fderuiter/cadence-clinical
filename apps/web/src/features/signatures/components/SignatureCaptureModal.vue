<template>
  <ClinicalModal
    id="signature-capture-modal"
    :is-open="isOpen"
    :teleport="false"
    :dismissible="!busy"
    size="sm"
    backdrop-class="signature-capture-backdrop"
    dialog-class="modal signature-capture-dialog"
    title="Electronic Signature & Identity Verification"
    aria-label="Electronic Signature Capture Modal"
    close-label="Close electronic signature dialog"
    @close="cancel"
  >
    <div ref="bodyRootRef" class="signature-capture-fields">
      <p class="modal-desc">
        To comply with <strong>FDA 21 CFR Part 11 / EU Annex 11</strong>, you
        must re-verify your credentials, select the legal meaning of signature,
        and record a reason for change.
      </p>

      <!-- Signer Identity & Role Fields -->
      <div class="form-group">
        <label for="sig-signer-name">Signer Full Name</label>
        <input
          id="sig-signer-name"
          v-model="signerNameVal"
          type="text"
          placeholder="e.g. John Doe"
          :disabled="busy"
          class="form-control"
        />
      </div>

      <div class="form-group">
        <label for="sig-role">Signer Role</label>
        <select
          id="sig-role"
          v-model="signerRoleVal"
          :disabled="busy || lockSignerRole"
        >
          <option value="Subject">Subject / Participant</option>
          <option value="PI">PI / Principal Investigator</option>
          <option value="Site CRC">Site CRC</option>
          <option value="Investigator">Investigator</option>
          <option value="Sponsor Admin">Sponsor Admin</option>
          <option value="Trial Data Manager">Trial Data Manager</option>
          <option value="Sponsor Designer">Sponsor Designer</option>
          <option value="Unblinded Statistician">Unblinded Statistician</option>
          <option value="Pharmacist">Pharmacist</option>
          <option value="Data Manager">Data Manager</option>
          <option value="Auditor">Auditor</option>
        </select>
        <span
          v-if="lockSignerRole"
          class="verified-role-hint"
          data-testid="sig-verified-oidc-role"
        >
          Bound to verified OIDC role ({{ signerRoleVal }})
        </span>
      </div>

      <!-- Reuse GxpCredentialsInput -->
      <!-- prettier-ignore -->
      <GxpCredentialsInput
        v-model:username="usernameVal"
        v-model:totp="totp"
        :password-reentry-required="needsPasswordReentry"
        data-pragma="pragma: allowlist secret"
        :disabled="busy"
        @keyup-enter="confirm"
        v-model:password="password"/><!-- pragma: allowlist secret -->

      <div class="form-group">
        <label for="sig-meaning">Meaning of Signature</label>
        <select
          id="sig-meaning"
          v-model="meaningOfSigning"
          data-testid="sig-meaning-select"
          :disabled="busy || lockMeaning"
        >
          <option v-for="m in availableMeanings" :key="m" :value="m">
            {{ m }}
          </option>
        </select>
      </div>

      <div class="form-group last-group">
        <label for="sig-change-reason">Reason for Change</label>
        <textarea
          id="sig-change-reason"
          v-model="changeReason"
          data-testid="sig-change-reason-input"
          rows="2"
          class="form-control sig-change-reason-textarea"
          placeholder="Document clinical or operational justification (minimum 10 characters)..."
          :disabled="busy"
          aria-describedby="sig-change-reason-hint sig-change-reason-count"
        />
        <div class="sig-reason-helper">
          <span id="sig-change-reason-hint">
            Minimum {{ MINIMUM_CHANGE_REASON_LENGTH }} characters required
            before verification
          </span>
          <span
            id="sig-change-reason-count"
            class="sig-reason-counter tabular-nums"
            data-testid="sig-change-reason-count"
          >
            {{ trimmedChangeReasonLength }} chars ({{
              MINIMUM_CHANGE_REASON_LENGTH
            }}
            min)
          </span>
        </div>
      </div>

      <ModalErrorAlert
        id="sig-error-msg"
        :error="error"
        retry-label="Retry"
        dismiss-label="Dismiss"
        @retry="handleRetry"
        @dismiss="error = ''"
      />
    </div>

    <template #footer>
      <button
        id="btn-cancel-sig"
        type="button"
        class="btn btn-cancel"
        :disabled="busy"
        @click="cancel"
      >
        Cancel
      </button>
      <button
        id="btn-confirm-sig"
        type="button"
        class="btn btn-primary"
        :disabled="busy"
        @click="confirm"
      >
        {{ busy ? "Signing..." : "Verify & Sign" }}
      </button>
    </template>
  </ClinicalModal>
</template>

<script>
export const CANONICAL_ATTESTATION_MEANINGS = [
  "Authored",
  "Reviewed",
  "Approved",
  "Verified",
  "Responsibility",
  "Consented",
  "Withdrawn",
];

export const DEFAULT_MEANINGS = [
  "Approved",
  "Reviewed",
  "Responsibility",
  "Withdrawn",
];

export const DEFAULT_REASONS = [
  "I agree to participate",
  "Investigator Certification",
  "I have read, understood, and agree to participate in this research study",
  "SPONSOR_APPROVAL",
  "INVESTIGATOR_SIGNATURE",
  "TECHNICAL_QC",
  "CLINICAL_QC",
  "SYSTEM_SEAL",
];

export const SHARED_SIGNATURE_MODAL_PROPS = {
  username: { type: String, default: "" },
  signerName: { type: String, default: "" },
  signerRole: { type: String, default: "" },
  role: { type: String, default: "" },
  lockSignerRole: { type: Boolean, default: false },
  meaning: { type: String, default: "Approved" },
  meanings: { type: Array, default: null },
  lockMeaning: { type: Boolean, default: false },
  initialChangeReason: { type: String, default: "" },
  semanticAction: { type: String, default: "" },
  onSign: { type: Function, default: null },
  reasons: { type: Array, default: null },
};
</script>

<script setup>
import { computed, nextTick, ref, watch, inject } from "vue";
import { ClinicalModal, deriveSignerRoleFromClaims, ModalErrorAlert } from "ui";
import { MINIMUM_CHANGE_REASON_LENGTH } from "../../../api/changeReason";
import { useAuthStore } from "../../../stores/auth.js";
import GxpCredentialsInput from "./GxpCredentialsInput.vue";

const props = defineProps({
  ...SHARED_SIGNATURE_MODAL_PROPS,
  isOpen: {
    type: Boolean,
    required: true,
  },
  actionUrl: {
    type: String,
    required: true,
  },
});

const emit = defineEmits(["cancel", "success", "error", "update:meaning"]);

const bodyRootRef = ref(null);

function normalizeAttestationMeaning(raw) {
  const trimmed = typeof raw === "string" ? raw.trim() : "";
  if (!trimmed) return "";
  const found = CANONICAL_ATTESTATION_MEANINGS.find(
    (candidate) => candidate.toLowerCase() === trimmed.toLowerCase()
  );
  return found || "";
}

const availableMeanings = computed(() => {
  if (Array.isArray(props.meanings) && props.meanings.length > 0) {
    const filtered = props.meanings
      .map((item) => normalizeAttestationMeaning(item))
      .filter(Boolean);
    if (filtered.length > 0) {
      return [...new Set(filtered)];
    }
  }
  const explicitMeaning = normalizeAttestationMeaning(props.meaning);
  if (explicitMeaning && !DEFAULT_MEANINGS.includes(explicitMeaning)) {
    return [explicitMeaning, ...DEFAULT_MEANINGS];
  }
  return DEFAULT_MEANINGS;
});

function resolveDefaultMeaning() {
  const explicit = normalizeAttestationMeaning(props.meaning);
  if (explicit && availableMeanings.value.includes(explicit)) {
    return explicit;
  }
  return availableMeanings.value[0] || "Approved";
}

function resolveInitialChangeReason() {
  if (
    typeof props.initialChangeReason === "string" &&
    props.initialChangeReason.trim()
  ) {
    return props.initialChangeReason;
  }
  return "";
}

function resolveDefaultSignerRole() {
  const explicit = props.signerRole || props.role;
  if (explicit) {
    return explicit;
  }
  try {
    const authStore = useAuthStore();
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
    );
  } catch {
    return deriveSignerRoleFromClaims(
      { username: props.username || "", roles: [] },
      "Subject"
    );
  }
}

const usernameVal = ref(props.username);
const signerNameVal = ref(props.signerName || props.username || "");
const signerRoleVal = ref(resolveDefaultSignerRole());
const password = ref("");
const totp = ref("");
const meaningOfSigning = ref(resolveDefaultMeaning());
const changeReason = ref(resolveInitialChangeReason());
const busy = ref(false);
const error = ref("");
const needsPasswordReentry = ref(false);

// Inject dynamic decoupled signature service
const signatureService = inject("signatureService", null);

const availableReasons = computed(() => {
  const source =
    Array.isArray(props.reasons) && props.reasons.length > 0
      ? props.reasons
      : DEFAULT_REASONS;
  return source
    .filter((item) => typeof item === "string")
    .map((item) => item.trim())
    .filter((item) => item.length >= MINIMUM_CHANGE_REASON_LENGTH);
});

const trimmedChangeReasonLength = computed(
  () => changeReason.value.trim().length
);

watch(meaningOfSigning, (nextMeaning) => {
  if (nextMeaning) {
    emit("update:meaning", nextMeaning);
  }
});

watch(
  () => [props.meaning, props.meanings],
  () => {
    const resolved = resolveDefaultMeaning();
    if (!availableMeanings.value.includes(meaningOfSigning.value)) {
      meaningOfSigning.value = resolved;
    } else if (
      props.meaning &&
      normalizeAttestationMeaning(props.meaning) === resolved
    ) {
      meaningOfSigning.value = resolved;
    }
  }
);

watch(
  () => props.initialChangeReason,
  (nextInitial) => {
    if (
      !changeReason.value &&
      typeof nextInitial === "string" &&
      nextInitial.trim()
    ) {
      changeReason.value = nextInitial;
    }
  }
);

watch(
  () => props.isOpen,
  (newVal) => {
    if (newVal) {
      usernameVal.value = props.username;
      signerNameVal.value = props.signerName || props.username || "";
      signerRoleVal.value = resolveDefaultSignerRole();
      password.value = "";
      totp.value = "";
      meaningOfSigning.value = resolveDefaultMeaning();
      changeReason.value = resolveInitialChangeReason();
      busy.value = false;
      error.value = "";
      needsPasswordReentry.value = false;
    }
  }
);

watch(password, (nextPassword) => {
  if (nextPassword) {
    needsPasswordReentry.value = false;
  }
});

watch(error, (nextError) => {
  if (!nextError) return;
  void nextTick(() => {
    const el = bodyRootRef.value?.querySelector("#sig-error-msg");
    if (el && typeof el.scrollIntoView === "function") {
      el.scrollIntoView({ block: "nearest" });
    }
  });
});

watch(
  () => props.username,
  (newVal) => {
    usernameVal.value = newVal;
    if (!signerNameVal.value) {
      signerNameVal.value = newVal;
    }
  }
);

watch(
  () => props.signerName,
  (newVal) => {
    if (newVal) signerNameVal.value = newVal;
  }
);

watch(
  () => props.signerRole || props.role,
  () => {
    signerRoleVal.value = resolveDefaultSignerRole();
  }
);

function cancel() {
  password.value = "";
  totp.value = "";
  error.value = "";
  busy.value = false;
  needsPasswordReentry.value = false;
  emit("cancel");
}

function focusModalField(selector) {
  const el =
    bodyRootRef.value?.querySelector(selector) ||
    (typeof document !== "undefined" ? document.querySelector(selector) : null);
  if (el && typeof el.focus === "function") {
    el.focus();
  }
}

async function handleRetry() {
  if (!usernameVal.value) {
    focusModalField("#sig-username");
    return;
  }
  if (!password.value) {
    needsPasswordReentry.value = true;
    focusModalField("#sig-password");
    return;
  }
  if (!normalizeAttestationMeaning(meaningOfSigning.value)) {
    focusModalField("#sig-meaning");
    return;
  }
  if (changeReason.value.trim().length < MINIMUM_CHANGE_REASON_LENGTH) {
    focusModalField("#sig-change-reason");
    return;
  }
  await confirm();
}

function mapMeaningToEtmfSigningReason(meaning) {
  switch (meaning) {
    case "Reviewed":
      return "REVIEW";
    case "Authored":
      return "AUTHOR";
    case "Responsibility":
      return "INVESTIGATOR_SIGNATURE";
    case "Verified":
      return "CLINICAL_QC";
    case "Withdrawn":
      return "DATA_LOCK";
    case "Approved":
    case "Consented":
    default:
      return "APPROVAL";
  }
}

function isFailedSignoffOutcome(result) {
  if (result === false) return true;
  if (!result || typeof result !== "object") return false;
  if (result.error || result.persisted === false) return true;
  if (
    typeof result.kind === "string" &&
    result.kind !== "signed" &&
    result.kind !== "saved"
  ) {
    return true;
  }
  if (
    typeof result.status === "string" &&
    ["FAILED", "ERROR", "REJECTED", "DENIED"].includes(
      result.status.toUpperCase()
    )
  ) {
    return true;
  }
  return false;
}

async function confirm() {
  if (!usernameVal.value) {
    error.value = "Username is required.";
    return;
  }
  if (!password.value) {
    error.value = "Password is required.";
    return;
  }
  const resolvedMeaning = normalizeAttestationMeaning(meaningOfSigning.value);
  if (!resolvedMeaning) {
    error.value = "Meaning of signature is required.";
    return;
  }
  const cleanChangeReason = changeReason.value.trim();
  if (!cleanChangeReason) {
    error.value = `Reason for change is required (minimum ${MINIMUM_CHANGE_REASON_LENGTH} characters).`;
    return;
  }
  if (cleanChangeReason.length < MINIMUM_CHANGE_REASON_LENGTH) {
    error.value = `Reason for change must be at least ${MINIMUM_CHANGE_REASON_LENGTH} characters.`;
    return;
  }

  const u = usernameVal.value;
  const p = password.value;
  const t = totp.value || null;
  const sName = signerNameVal.value || u;
  const sRole = signerRoleVal.value || resolveDefaultSignerRole();

  // IMMEDIATELY clear sensitive fields to comply with GxP no-leak mandates
  password.value = "";
  totp.value = "";
  needsPasswordReentry.value = false;
  error.value = "";
  busy.value = true;

  try {
    const service = signatureService;
    if (!service) {
      throw new Error("No decoupled signature service is provided.");
    }

    // Step 1: Gateway step-up re-authentication
    const reauthRes = await service.verifySignature({
      username: u,
      password: p,
      totp: t,
      action: props.actionUrl,
      semanticAction:
        props.semanticAction ||
        (props.actionUrl.includes("capture-consent")
          ? "econsent.consent.capture"
          : undefined),
    });

    const sigToken = reauthRes.sig_token;

    // Step 2: Call document sign-off (either via props callback or internal client)
    let signoffResult;
    const metadata = {
      signerName: sName,
      signerRole: sRole,
      meaningOfSigning: resolvedMeaning,
      changeReason: cleanChangeReason,
      signingReason: cleanChangeReason,
    };

    if (props.onSign) {
      signoffResult = await props.onSign(sigToken, cleanChangeReason, metadata);
      if (isFailedSignoffOutcome(signoffResult)) {
        const failureMsg =
          (signoffResult &&
            typeof signoffResult === "object" &&
            (signoffResult.message || signoffResult.error)) ||
          "Signature action could not be completed.";
        throw new Error(String(failureMsg));
      }
    } else {
      // Extract document ID from actionUrl if possible, or assume it's handled by caller
      const docIdMatch = props.actionUrl.match(
        /\/documents\/([^/]+)\/sign-off/
      );
      if (!docIdMatch) {
        throw new Error("Unable to extract document ID from action URL.");
      }
      const documentId = docIdMatch[1];
      signoffResult = await service.signDocument(
        documentId,
        { signingReason: mapMeaningToEtmfSigningReason(resolvedMeaning) },
        {
          changeReason: cleanChangeReason,
          sigToken,
        }
      );
    }

    emit("success", signoffResult);
  } catch (err) {
    console.error("Signature verification / sign-off error:", err);

    // Map invalid credentials, ROLE_INSUFFICIENT, expired/missing step-up token, and signing failures to actionable UI messages.
    let displayError = "An unexpected error occurred during digital signing.";

    const errMessage = err.message || "";
    const errResponse = err.response || {};
    const errData = errResponse.data || {};
    const errDetail = errData.detail || "";

    if (
      errMessage.includes("ROLE_INSUFFICIENT") ||
      errDetail === "ROLE_INSUFFICIENT"
    ) {
      displayError =
        "Forbidden: Your role does not possess permissions to sign documents.";
    } else if (
      errMessage.includes("REAUTHENTICATION_REQUIRED") ||
      errDetail === "REAUTHENTICATION_REQUIRED" ||
      errMessage.includes("expired") ||
      errDetail.includes("expired")
    ) {
      displayError =
        "Identity verification expired or invalid. Please try again.";
    } else if (
      errMessage.includes("Invalid credentials") ||
      errDetail.includes("Invalid credentials") ||
      errMessage.includes("401") ||
      errResponse.status === 401
    ) {
      displayError = "Identity verification failed: Invalid credentials.";
    } else if (errDetail) {
      displayError = `Signing failed: ${errDetail}`;
    } else if (errMessage) {
      displayError = `Signing failed: ${errMessage}`;
    }

    error.value = displayError;
    needsPasswordReentry.value = !password.value;
    emit("error", err);
  } finally {
    busy.value = false;
  }
}

// Expose internal state variables for compatibility with test assertions
defineExpose({
  password,
  totp,
  signerNameVal,
  signerRoleVal,
  meaningOfSigning,
  changeReason,
  signingReason: changeReason,
  availableReasons,
  availableMeanings,
  needsPasswordReentry,
});
</script>

<style scoped>
:deep(.signature-capture-dialog) {
  max-width: 450px;
  color: var(--semantic-color-text-dark);
}

.signature-capture-fields {
  min-width: 0;
}

.modal-desc {
  margin: 0 0 10px 0;
  font-size: 13px;
  color: var(--semantic-color-text-body);
  line-height: 1.4;
}

.form-group,
:deep(.gxp-credentials-input .form-group) {
  margin-bottom: 8px;
}

.form-group.last-group {
  margin-bottom: 10px;
}

.verified-role-hint {
  display: block;
  margin-top: 4px;
  font-size: var(--font-size-2xs);
  color: var(--semantic-color-text-secondary);
}

label {
  display: block;
  font-weight: 500;
  margin-bottom: 4px;
  font-size: 13px;
  color: var(--semantic-color-text-secondary);
}

.form-control,
select,
:deep(.gxp-credentials-input input) {
  box-sizing: border-box;
  width: 100%;
  min-width: 0;
  padding: 6px 10px;
  font-size: 13px;
  background: var(--semantic-color-surface);
  color: var(--semantic-color-text);
  border: 1px solid var(--semantic-color-border-control);
  border-radius: var(--radius-sm, 4px);
}

.sig-change-reason-textarea {
  resize: vertical;
  min-height: 48px;
  font-family: inherit;
  line-height: 1.4;
}

.sig-reason-helper {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  align-items: baseline;
  gap: 4px 8px;
  margin-top: 4px;
  font-size: var(--font-size-2xs);
  color: var(--semantic-color-text-secondary);
}

.sig-reason-counter {
  font-family: var(--font-mono);
  font-variant-numeric: tabular-nums;
}

.btn {
  padding: 6px 12px;
  font-size: 13px;
  cursor: pointer;
  border-radius: var(--radius-sm, 4px);
  font-weight: 500;
  max-width: 100%;
  box-sizing: border-box;
}

.btn-cancel {
  border: 1px solid var(--semantic-color-border-control);
  background: var(--semantic-color-surface);
  color: var(--semantic-color-text-dark);
}

.btn-primary {
  background: var(--semantic-color-primary);
  color: var(--semantic-color-text-on-primary);
  border: 1px solid var(--semantic-color-primary-dark);
}

.btn-primary:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

/* Accessible focus outline ring */
.form-control:focus:not(:focus-visible),
select:focus:not(:focus-visible),
textarea:focus:not(:focus-visible),
button:focus:not(:focus-visible) {
  outline: none;
}

.form-control:focus-visible,
select:focus-visible,
textarea:focus-visible,
button:focus-visible {
  outline: var(--focus-ring-width, 3px) solid
    var(--focus-ring-color, var(--accent));
  outline-offset: var(--focus-ring-offset, 2px);
  box-shadow: 0 0 0 2px
    var(--focus-ring-halo-color, var(--semantic-color-text-on-solid));
}

/* Touch Target Sizes for mobile and tablet devices */
@media (max-width: 1024px) {
  .form-control,
  select,
  textarea,
  .btn,
  :deep(.gxp-credentials-input input) {
    min-height: 48px;
    padding: 10px 14px;
    font-size: 16px;
  }
}

:deep(.signature-capture-backdrop) {
  z-index: 10010; /* deid-ignore: CSS stacking z-index, not a postal code */
}
</style>
