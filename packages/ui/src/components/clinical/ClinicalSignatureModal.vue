<template>
  <ClinicalModal
    :id="id"
    :is-open="isOpen"
    :teleport="teleport"
    :dismissible="!busy"
    :restore-focus="restoreFocus"
    :fallback-focus="fallbackFocus"
    :aria-describedby="attestationSummaryId"
    size="md"
    :backdrop-class="computedBackdropClass"
    dialog-class="clinical-signature-dialog"
    :title="title"
    :close-label="closeLabel"
    @close="handleCancel"
  >
    <template #header="{ titleId }">
      <div class="sig-header-copy">
        <h2 :id="titleId" class="sig-modal-title">{{ title }}</h2>
        <p v-if="headerSubtitle" class="sig-modal-subtitle">
          {{ headerSubtitle }}
        </p>
      </div>
    </template>

    <div ref="bodyRootRef" class="sig-modal-content">
      <!-- Top Zone: Pinned Attestation Record Band -->
      <section
        :id="attestationSummaryId"
        class="sig-attestation-band"
        aria-label="Attestation Record"
        data-testid="sig-attestation-band"
      >
        <div class="sig-attestation-eyebrow">ATTESTATION RECORD</div>
        <dl class="sig-attestation-grid">
          <div class="sig-attestation-item">
            <dt class="sig-attestation-label">Target Record</dt>
            <dd class="sig-attestation-value" data-testid="sig-record-title">
              {{ attestation.recordTitle }}
            </dd>
          </div>
          <div class="sig-attestation-item">
            <dt class="sig-attestation-label">Exact Revision</dt>
            <dd
              class="sig-attestation-value sig-tabular"
              data-testid="sig-record-version"
            >
              {{ attestation.recordVersion }}
            </dd>
          </div>
          <div class="sig-attestation-item">
            <dt class="sig-attestation-label">Authenticated Signer</dt>
            <dd
              class="sig-attestation-value sig-signer-locked"
              data-testid="sig-authenticated-signer"
            >
              <span>{{ formattedSigner }}</span>
              <ClinicalIcon
                name="lock"
                :size="16"
                class="sig-lock-icon"
                aria-hidden="true"
              />
            </dd>
          </div>
          <div class="sig-attestation-item">
            <dt class="sig-attestation-label">Verified Role</dt>
            <dd
              class="sig-attestation-value"
              data-testid="sig-verified-oidc-role"
            >
              <template v-if="showRoleSelect">
                <select
                  id="sig-role"
                  v-model="selectedRole"
                  class="sig-control sig-inline-select"
                  aria-label="Verified Role"
                  :disabled="busy || !allowRoleSelection"
                >
                  <option
                    v-for="roleOpt in roleOptions"
                    :key="roleOpt"
                    :value="roleOpt"
                  >
                    {{ roleOpt }}
                  </option>
                </select>
              </template>
              <template v-else>
                <span>{{ selectedRole }} (OIDC verified)</span>
              </template>
            </dd>
          </div>
        </dl>
        <div
          class="sig-attestation-time sig-tabular"
          data-testid="sig-attestation-time"
        >
          Attestation Time: {{ formattedTimestamp }}
        </div>
      </section>

      <div class="sig-divider" role="separator"></div>

      <!-- Lower Zone: Unavailable-Signing Gate (DESIGN.md:L170) -->
      <section
        v-if="isUnavailable"
        class="sig-unavailable-panel"
        role="status"
        aria-live="polite"
        data-testid="sig-unavailable-panel"
      >
        <h3 class="sig-section-heading">Signing Unavailable</h3>
        <p class="sig-unavailable-reason">
          {{ unavailableReason }}
        </p>
      </section>

      <!-- Lower Zone: Active Step-Up Identity Verification Form -->
      <form
        v-else
        class="sig-verification-form"
        novalidate
        @submit.prevent="handleSubmit"
      >
        <h3 class="sig-section-heading">Step-Up Identity Verification</h3>

        <!-- Legacy compatibility inputs ONLY when mounted via deprecated adapter without attestation -->
        <div v-if="allowLegacyIdentityEdit" class="sig-legacy-grid">
          <div class="sig-field">
            <label for="sig-signer-name" class="sig-label"
              >Signer Full Name</label
            >
            <input
              id="sig-signer-name"
              v-model="legacySignerName"
              type="text"
              class="sig-control"
              :disabled="busy"
            />
          </div>
          <div v-if="showLegacyUsername" class="sig-field">
            <label for="sig-username" class="sig-label">Username</label>
            <input
              id="sig-username"
              v-model="legacyUsername"
              type="text"
              class="sig-control"
              :disabled="busy"
            />
          </div>
        </div>

        <div class="sig-field">
          <label for="sig-reason" class="sig-label">Meaning of Signing</label>
          <select
            id="sig-reason"
            v-model="selectedMeaningCode"
            data-testid="sig-meaning-select"
            class="sig-control"
            :disabled="busy"
          >
            <option value="" disabled>-- Select Meaning of Signing --</option>
            <option
              v-for="opt in normalizedMeanings"
              :key="opt.code"
              :value="opt.code"
            >
              {{ opt.label }}
            </option>
          </select>
          <p
            v-if="bindingStatement"
            class="sig-binding-note sig-tabular"
            data-testid="sig-binding-statement"
          >
            {{ bindingStatement }}
          </p>
        </div>

        <div v-if="allowCustomReason" class="sig-field">
          <label
            id="sig-reason-custom-label"
            for="sig-reason-custom"
            class="sig-label"
          >
            {{
              isOtherMeaning
                ? `${customReasonLabel} (Required)`
                : `${customReasonLabel} (Optional)`
            }}
          </label>
          <textarea
            id="sig-reason-custom"
            v-model="customReason"
            data-testid="sig-custom-reason"
            class="sig-control sig-textarea"
            rows="2"
            :disabled="busy"
            :required="isOtherMeaning || undefined"
            :aria-required="isOtherMeaning ? 'true' : undefined"
            placeholder="Add a brief note if you selected 'Other'..."
          ></textarea>
        </div>

        <div
          :class="[
            'sig-credentials-grid',
            { 'sig-credentials-grid--single': !showTotp },
          ]"
        >
          <div class="sig-field">
            <label
              id="sig-password-label"
              for="sig-password"
              class="sig-label"
              >{{ credentialLabel }}</label
            >
            <input
              id="sig-password"
              v-model="password"
              v-bind="credentialInputAttrs"
              class="sig-control"
              :placeholder="credentialPlaceholder"
              :disabled="busy"
              :aria-invalid="needsPasswordReentry ? 'true' : undefined"
              :aria-describedby="
                needsPasswordReentry ? 'sig-password-reentry-cue' : undefined
              "
              @keyup.enter="handleSubmit"
            />
            <p
              v-if="needsPasswordReentry"
              id="sig-password-reentry-cue"
              data-testid="sig-password-reentry-cue"
              class="sig-reentry-cue"
              role="status"
              aria-live="polite"
            >
              {{ reentryCueText }}
            </p>
          </div>

          <div v-if="showTotp" class="sig-field">
            <label for="sig-totp" class="sig-label">{{
              requireTotp
                ? "MFA / 6-digit TOTP code (Required)"
                : "MFA / TOTP (Optional)"
            }}</label>
            <input
              id="sig-totp"
              v-model="totp"
              type="text"
              inputmode="numeric"
              maxlength="6"
              autocomplete="one-time-code"
              class="sig-control sig-tabular"
              :placeholder="requireTotp ? '000000' : '6-digit code'"
              :disabled="busy"
              :required="requireTotp || undefined"
              :aria-required="requireTotp ? 'true' : undefined"
              :aria-describedby="requireTotp ? 'sig-totp-helper' : undefined"
              @input="handleTotpInput"
              @keyup.enter="handleSubmit"
            />
            <p
              v-if="requireTotp"
              id="sig-totp-helper"
              class="sig-binding-note"
              data-testid="sig-totp-helper"
            >
              Enter the current 6-digit code from your authenticator app
            </p>
          </div>
        </div>

        <ModalErrorAlert
          id="sig-error-msg"
          :error="effectiveError"
          retry-label="Retry"
          dismiss-label="Dismiss"
          @retry="handleRetry"
          @dismiss="handleDismissError"
        />
      </form>
    </div>

    <template #footer>
      <div class="sig-footer-layout">
        <span v-if="!isUnavailable" class="sig-footer-hint">
          Credentials are cleared immediately on submit
        </span>
        <span v-else class="sig-footer-hint">
          Electronic signing is currently gated
        </span>
        <div class="sig-footer-actions">
          <button
            id="btn-cancel-sig"
            type="button"
            class="sig-btn sig-btn-secondary"
            :disabled="busy"
            @click="handleCancel"
          >
            {{ isUnavailable ? "Close" : "Cancel" }}
          </button>
          <button
            v-if="isUnavailable && unavailableActionLabel"
            id="btn-unavailable-action-sig"
            type="button"
            class="sig-btn sig-btn-primary"
            :disabled="busy"
            @click="emit('unavailable-action')"
          >
            {{ unavailableActionLabel }}
          </button>
          <button
            v-if="!isUnavailable"
            id="btn-confirm-sig"
            type="button"
            class="sig-btn sig-btn-primary"
            :disabled="busy"
            @click="handleSubmit"
          >
            {{ busy ? "Signing..." : "Verify & Sign" }}
          </button>
        </div>
      </div>
    </template>
  </ClinicalModal>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import {
  CANONICAL_SIGNER_ROLES,
  SIGNATURE_PASSWORD_INPUT_ATTRS,
  formatAttestationTimestamp,
  normalizeSigningMeanings,
  requiresCustomSignatureReason,
  resolveSignatureReason,
} from "../../../signing.js";
import ModalErrorAlert from "../ModalErrorAlert.vue";
import ClinicalIcon from "./ClinicalIcon.vue";
import ClinicalModal from "./ClinicalModal.vue";
import type {
  ClinicalSignatureSubmitPayload,
  FocusTarget,
  Part11AttestationContext,
  Part11SigningAvailability,
  Part11SigningMeaning,
} from "./clinicalSignatureModalTypes";

export type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
  Part11SigningAvailability,
  Part11SigningMeaning,
};

const PIN_CREDENTIAL_INPUT_ATTRS = Object.freeze({
  ...SIGNATURE_PASSWORD_INPUT_ATTRS,
  autocomplete: "off",
  inputmode: "numeric",
  pattern: "[0-9]*",
});

const props = withDefaults(
  defineProps<{
    isOpen: boolean;
    attestation: Part11AttestationContext;
    id?: string;
    title?: string;
    closeLabel?: string;
    busy?: boolean;
    error?: string | Error | null;
    teleport?: boolean | string;
    restoreFocus?: FocusTarget;
    fallbackFocus?: FocusTarget;
    backdropClass?: string;
    showTotp?: boolean;
    requireTotp?: boolean;
    credentialMode?: "password" | "pin";
    allowCustomReason?: boolean;
    customReasonLabel?: string;
    defaultMeaningCode?: string;
    attestationTimestamp?: Date | string | number;
    allowLegacyIdentityEdit?: boolean;
    showLegacyUsername?: boolean;
    showLegacyRoleSelect?: boolean;
  }>(),
  {
    id: "clinical-signature-modal",
    title: "Electronic Signature & Identity Verification",
    closeLabel: "Close electronic signature dialog",
    busy: false,
    error: "",
    teleport: false,
    restoreFocus: undefined,
    fallbackFocus: undefined,
    backdropClass: "",
    showTotp: true,
    requireTotp: false,
    credentialMode: "password",
    allowCustomReason: false,
    customReasonLabel: "Additional Note",
    defaultMeaningCode: "",
    attestationTimestamp: undefined,
    allowLegacyIdentityEdit: false,
    showLegacyUsername: false,
    showLegacyRoleSelect: false,
  }
);

const computedBackdropClass = computed(() =>
  ["clinical-signature-backdrop", props.backdropClass].filter(Boolean).join(" ")
);

const emit = defineEmits<{
  submit: [payload: ClinicalSignatureSubmitPayload];
  cancel: [];
  retry: [];
  "dismiss-error": [];
  "unavailable-action": [];
}>();

const bodyRootRef = ref<HTMLElement | null>(null);
const password = ref("");
const totp = ref("");
const customReason = ref("");
const selectedMeaningCode = ref("");
const selectedRole = ref(props.attestation.verifiedRole || "Subject");
const legacySignerName = ref(
  props.attestation.authenticatedSigner?.fullName ||
    props.attestation.authenticatedSigner?.username ||
    ""
);
const legacyUsername = ref(
  props.attestation.authenticatedSigner?.username || ""
);
const localError = ref("");
const needsPasswordReentry = ref(false);
const openedAt = ref<Date>(new Date());

const attestationSummaryId = computed(() => `${props.id}-attestation`);
const allowRoleSelection = computed(() =>
  Boolean(props.attestation.allowRoleSelection)
);
const showRoleSelect = computed(
  () => allowRoleSelection.value || props.showLegacyRoleSelect
);

const roleOptions = computed(() => {
  const roles = [...CANONICAL_SIGNER_ROLES];
  if (selectedRole.value && !roles.includes(selectedRole.value as never)) {
    roles.unshift(selectedRole.value as never);
  }
  return roles;
});

const normalizedMeanings = computed<Part11SigningMeaning[]>(() =>
  normalizeSigningMeanings(props.attestation.meaningOptions)
);

const selectedMeaning = computed(
  () =>
    normalizedMeanings.value.find(
      (item) => item.code === selectedMeaningCode.value
    ) ?? null
);

const bindingStatement = computed(() => {
  if (!selectedMeaning.value) return "";
  return `Your signature permanently binds to ${props.attestation.recordVersion} as ${selectedMeaning.value.label}.`;
});

const isPinMode = computed(() => props.credentialMode === "pin");
const isOtherMeaning = computed(() =>
  requiresCustomSignatureReason(selectedMeaningCode.value)
);
const credentialLabel = computed(() => {
  if (isPinMode.value) return "Security PIN";
  return props.showTotp ? "Password" : "Account Password";
});
const credentialPlaceholder = computed(() => {
  if (isPinMode.value) return "Enter your numeric security PIN...";
  return props.showTotp
    ? "Enter your password..."
    : "Enter your account password...";
});
const credentialInputAttrs = computed(() =>
  isPinMode.value ? PIN_CREDENTIAL_INPUT_ATTRS : SIGNATURE_PASSWORD_INPUT_ATTRS
);
const reentryCueText = computed(() =>
  isPinMode.value
    ? "For 21 CFR Part 11 security, your Security PIN was cleared. Re-enter your Security PIN to retry."
    : "For 21 CFR Part 11 security, your password was cleared. Re-enter your password to retry."
);

const headerSubtitle = computed(() => {
  const parts = [
    props.attestation.recordType,
    props.attestation.recordScope,
  ].filter((part) => typeof part === "string" && part.trim().length > 0);
  return parts.join(" · ");
});

const formattedSigner = computed(() => {
  const fullName =
    (props.allowLegacyIdentityEdit
      ? legacySignerName.value
      : props.attestation.authenticatedSigner?.fullName) || "";
  const username =
    (props.showLegacyUsername
      ? legacyUsername.value
      : props.attestation.authenticatedSigner?.username) || "";
  if (fullName && username && fullName !== username) {
    return `${fullName} (${username})`;
  }
  return fullName || username || "Authenticated User";
});

const formattedTimestamp = computed(() =>
  formatAttestationTimestamp(
    props.attestationTimestamp ?? openedAt.value,
    props.attestation.siteTimezone
  )
);

const isUnavailable = computed(
  () => props.attestation.availability?.canSign === false
);
const unavailableReason = computed(() =>
  props.attestation.availability && !props.attestation.availability.canSign
    ? props.attestation.availability.reason
    : ""
);
const unavailableActionLabel = computed(() =>
  props.attestation.availability && !props.attestation.availability.canSign
    ? props.attestation.availability.actionLabel || ""
    : ""
);

const effectiveError = computed(() => localError.value || props.error || "");

function resetFormState() {
  openedAt.value = new Date();
  selectedRole.value = props.attestation.verifiedRole || "Subject";
  legacySignerName.value =
    props.attestation.authenticatedSigner?.fullName ||
    props.attestation.authenticatedSigner?.username ||
    "";
  legacyUsername.value = props.attestation.authenticatedSigner?.username || "";
  password.value = "";
  totp.value = "";
  customReason.value = "";
  if (
    props.defaultMeaningCode &&
    normalizedMeanings.value.some((m) => m.code === props.defaultMeaningCode)
  ) {
    selectedMeaningCode.value = props.defaultMeaningCode;
  } else {
    selectedMeaningCode.value =
      normalizedMeanings.value.length === 1
        ? normalizedMeanings.value[0].code
        : "";
  }
  localError.value = "";
  needsPasswordReentry.value = false;
}

watch(
  () => props.isOpen,
  (open) => {
    if (open) {
      resetFormState();
    } else {
      password.value = "";
      totp.value = "";
      customReason.value = "";
      needsPasswordReentry.value = false;
    }
  },
  { immediate: true }
);

watch(
  () => props.attestation.verifiedRole,
  (nextRole) => {
    if (nextRole) selectedRole.value = nextRole;
  }
);
watch(
  () => props.attestation.authenticatedSigner,
  (nextSigner) => {
    if (!nextSigner) return;
    legacyUsername.value = nextSigner.username || "";
    legacySignerName.value = nextSigner.fullName || nextSigner.username || "";
  },
  { deep: true }
);
watch(normalizedMeanings, (nextMeanings) => {
  if (
    selectedMeaningCode.value &&
    !nextMeanings.some((m) => m.code === selectedMeaningCode.value)
  ) {
    selectedMeaningCode.value = "";
  }
});
watch(password, (next) => {
  if (next) needsPasswordReentry.value = false;
});
watch(
  () => props.error,
  (nextErr) => {
    if (nextErr && !password.value) needsPasswordReentry.value = true;
  }
);

function focusField(selector: string) {
  const el =
    bodyRootRef.value?.querySelector<HTMLElement>(selector) ||
    globalThis.document?.querySelector<HTMLElement>(selector);
  el?.focus();
}

function scrubCredentials() {
  password.value = "";
  totp.value = "";
  customReason.value = "";
  localError.value = "";
  needsPasswordReentry.value = false;
}

function handleCancel() {
  scrubCredentials();
  emit("cancel");
}

function handleDismissError() {
  localError.value = "";
  emit("dismiss-error");
}

function handleRetry() {
  const effectiveUsername = props.showLegacyUsername
    ? legacyUsername.value.trim()
    : props.attestation.authenticatedSigner?.username?.trim() || "";
  if (!effectiveUsername && props.showLegacyUsername) {
    return focusField("#sig-username");
  }
  if (!password.value) {
    needsPasswordReentry.value = true;
    return focusField("#sig-password");
  }
  emit("retry");
  handleSubmit();
}

function handleTotpInput(event: Event) {
  const input = event.target as HTMLInputElement | null;
  if (!input) return;
  const digits = input.value.replace(/\D/g, "").slice(0, 6);
  if (digits !== totp.value) totp.value = digits;
}

function handleSubmit() {
  if (isUnavailable.value || props.busy) return;

  const username = (
    props.showLegacyUsername
      ? legacyUsername.value
      : props.attestation.authenticatedSigner?.username || ""
  ).trim();
  if (!username) {
    localError.value = "Username is required.";
    return;
  }
  if (!password.value) {
    localError.value = isPinMode.value
      ? "Security PIN is required."
      : "Password is required.";
    focusField("#sig-password");
    return;
  }
  const normalizedTotp = totp.value.trim();
  if (props.showTotp && props.requireTotp && !/^\d{6}$/.test(normalizedTotp)) {
    localError.value =
      "Please enter a valid 6-digit authenticator code to apply your Part 11 signature.";
    focusField("#sig-totp");
    return;
  }
  if (!selectedMeaningCode.value) {
    localError.value = "Signing reason is required.";
    return;
  }
  const trimmedCustomReason = customReason.value.trim();
  if (props.allowCustomReason) {
    const reasonCheck = resolveSignatureReason(
      selectedMeaningCode.value,
      trimmedCustomReason
    );
    if (!reasonCheck.valid) {
      localError.value = reasonCheck.error || "Signing reason is required.";
      focusField("#sig-reason-custom");
      return;
    }
  }

  const submittedPassword = password.value;
  const submittedTotp = totp.value.trim() || null;
  const meaningCode = selectedMeaningCode.value;
  const meaningLabel = selectedMeaning.value?.label || meaningCode;
  const signerName = (
    props.allowLegacyIdentityEdit
      ? legacySignerName.value
      : props.attestation.authenticatedSigner?.fullName || username
  ).trim();
  const signerRole = selectedRole.value || props.attestation.verifiedRole;

  // Immediately scrub sensitive credential buffers before emitting
  scrubCredentials();

  const payload: ClinicalSignatureSubmitPayload = {
    username,
    password: submittedPassword,
    totp: submittedTotp,
    signerName: signerName || username,
    signerRole,
    meaningCode,
    meaningLabel,
    ...(props.allowCustomReason ? { customReason: trimmedCustomReason } : {}),
  };

  emit("submit", payload);
}

defineExpose({
  password,
  totp,
  customReason,
  selectedMeaningCode,
  selectedRole,
  legacySignerName,
  legacyUsername,
  needsPasswordReentry,
});
</script>

<style scoped>
:deep(.clinical-signature-dialog) {
  max-width: 540px;
  color: var(--semantic-color-text);
}

:deep(.clinical-signature-backdrop) {
  z-index: 10010; /* deid-ignore: CSS stacking z-index, not a postal code */
}

.sig-header-copy {
  min-width: 0;
}

.sig-modal-title {
  margin: 0;
  font-size: var(--font-size-lg);
  font-weight: 600;
  color: var(--semantic-color-text);
  line-height: 1.3;
}

.sig-modal-subtitle {
  margin: 4px 0 0;
  font-size: var(--font-size-xs);
  color: var(--semantic-color-text-secondary);
}

.sig-modal-content {
  min-width: 0;
}

.sig-attestation-band {
  background: var(--semantic-color-surface-muted);
  border: 1px solid var(--semantic-color-border);
  border-radius: var(--radius-md);
  padding: 16px;
}

.sig-attestation-eyebrow {
  font-size: var(--font-size-2xs);
  font-weight: 600;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--semantic-color-text-secondary);
  margin-bottom: 12px;
}

.sig-attestation-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 20px;
  margin: 0;
}

.sig-attestation-item {
  min-width: 0;
}

.sig-attestation-label {
  font-size: var(--font-size-2xs);
  font-weight: 500;
  color: var(--semantic-color-text-secondary);
  margin: 0;
}

.sig-attestation-value {
  margin: 4px 0 0;
  font-size: var(--font-size-sm);
  font-weight: 500;
  color: var(--semantic-color-text);
  overflow-wrap: anywhere;
}

.sig-signer-locked {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.sig-lock-icon {
  color: var(--semantic-color-text-secondary);
  flex-shrink: 0;
}

.sig-attestation-time {
  margin-top: 12px;
  padding-top: 10px;
  border-top: 1px solid var(--semantic-color-border);
  font-size: var(--font-size-xs);
  color: var(--semantic-color-text-secondary);
}

.sig-tabular {
  font-variant-numeric: var(--semantic-font-variant-numeric-tabular);
}

.sig-divider {
  border-top: 1px solid var(--semantic-color-border);
  margin: 16px 0;
}

.sig-section-heading {
  margin: 0 0 12px;
  font-size: var(--font-size-sm);
  font-weight: 600;
  color: var(--semantic-color-text);
}

.sig-unavailable-panel {
  background: var(--semantic-color-surface-muted);
  border: 1px solid var(--semantic-color-border);
  border-radius: var(--radius-sm);
  padding: 16px;
}

.sig-unavailable-reason {
  margin: 0;
  font-size: var(--font-size-sm);
  line-height: 1.5;
  color: var(--semantic-color-text);
}

.sig-verification-form {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.sig-legacy-grid,
.sig-credentials-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 16px;
}

.sig-credentials-grid--single {
  grid-template-columns: 1fr;
}

.sig-textarea {
  resize: vertical;
  min-height: 56px;
  font-family: inherit;
}

.sig-field {
  min-width: 0;
}

.sig-label {
  display: block;
  font-size: var(--font-size-xs);
  font-weight: 500;
  color: var(--semantic-color-text);
  margin-bottom: 6px;
}

.sig-control {
  box-sizing: border-box;
  width: 100%;
  min-width: 0;
  padding: 8px 10px;
  font-size: var(--font-size-sm);
  background: var(--semantic-color-surface);
  color: var(--semantic-color-text);
  border: 1px solid var(--semantic-color-border-control);
  border-radius: var(--radius-sm);
}

.sig-inline-select {
  padding: 4px 8px;
  font-size: var(--font-size-xs);
}

.sig-binding-note {
  margin: 6px 0 0;
  font-size: var(--font-size-xs);
  color: var(--semantic-color-text-secondary);
  line-height: 1.4;
}

.sig-reentry-cue {
  margin: 6px 0 0;
  padding: 6px 10px;
  border-radius: var(--radius-xs);
  border: 1px solid var(--semantic-color-orange-border);
  background: var(--semantic-color-orange-bg);
  color: var(--semantic-color-orange-text);
  font-size: var(--font-size-2xs);
  font-weight: 500;
  line-height: 1.4;
}

.sig-footer-layout {
  width: 100%;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.sig-footer-hint {
  font-size: var(--font-size-xs);
  color: var(--semantic-color-text-secondary);
}

.sig-footer-actions {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  margin-left: auto;
}

.sig-btn {
  padding: 8px 14px;
  font-size: var(--font-size-sm);
  font-weight: 500;
  border-radius: var(--radius-sm);
  cursor: pointer;
  box-sizing: border-box;
}

.sig-btn-secondary {
  background: var(--semantic-color-surface);
  color: var(--semantic-color-text);
  border: 1px solid var(--semantic-color-border-control);
}

.sig-btn-primary {
  background: var(--color-cadence-core);
  color: var(--semantic-color-cadence-action-text);
  border: 1px solid var(--color-cadence-core);
}

.sig-btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}
.sig-control:focus:not(:focus-visible),
.sig-btn:focus:not(:focus-visible) {
  outline: none;
}
.sig-control:focus-visible,
.sig-btn:focus-visible {
  outline: var(--focus-ring-width, 3px) solid
    var(--focus-ring-color, var(--accent));
  outline-offset: var(--focus-ring-offset, 2px);
  box-shadow: 0 0 0 2px
    var(--focus-ring-halo-color, var(--semantic-color-text-on-solid));
}
@media (max-width: 1024px) {
  .sig-control,
  .sig-btn {
    min-height: 48px;
    padding: 10px 14px;
    font-size: var(--font-size-md);
  }
}
@media (max-width: 576px) {
  .sig-legacy-grid,
  .sig-credentials-grid {
    grid-template-columns: 1fr;
  }
  .sig-footer-layout {
    flex-direction: column;
    align-items: stretch;
  }
  .sig-footer-hint {
    text-align: center;
  }
  .sig-footer-actions {
    width: 100%;
    margin-left: 0;
    flex-direction: column-reverse;
    align-items: stretch;
  }
  .sig-btn {
    width: 100%;
  }
}
@media (max-width: 340px) {
  .sig-attestation-grid {
    grid-template-columns: 1fr;
  }
}
@media (max-height: 480px) {
  .sig-footer-layout {
    gap: 4px;
  }
  .sig-footer-hint {
    font-size: var(--font-size-2xs);
    line-height: 1.2;
  }
  .sig-footer-actions {
    flex-direction: row;
    align-items: center;
  }
  .sig-btn {
    width: auto;
    flex: 1 1 0;
    min-height: 44px;
    padding: 6px 10px;
    font-size: var(--font-size-xs);
  }
}
</style>
