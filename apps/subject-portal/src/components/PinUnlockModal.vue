<template>
  <ClinicalModal
    id="portal-pin-unlock-modal"
    :is-open="sessionStore.pinUnlock.isOpen"
    :teleport="false"
    :dismissible="false"
    :close-on-backdrop="false"
    :show-close="false"
    dialog-class="portal-modal"
    :footer-class="
      sessionStore.pinUnlock.confirmingReset
        ? 'modal-footer-wrap'
        : 'modal-footer-between'
    "
    aria-labelledby="pin-unlock-title"
    initial-focus="#unlock-pin"
  >
    <template #header>
      <h2 id="pin-unlock-title" class="modal-title">
        {{
          sessionStore.pinUnlock.confirmingReset
            ? "Confirm Security PIN Reset"
            : "Device Locked - Enter Security PIN"
        }}
      </h2>
    </template>

    <div
      v-if="sessionStore.pinUnlock.confirmingReset"
      id="pin-reset-confirmation"
    >
      <div id="pin-reset-warning" class="pin-warning-alert" role="alert">
        <strong>Warning:</strong> Resetting your security PIN sets up a new PIN
        on this device, will permanently clear unsent survey drafts, and marks
        older locked offline entries without showing your health information.
        Answers already sent to your study team are not affected.
      </div>
      <p v-if="requiresIdentitySignIn" class="pin-reset-prompt">
        Please sign in with your participant account to verify your identity
        before setting a new security PIN, or contact your study site for
        assistance.
      </p>
      <p v-else class="pin-reset-prompt">
        Do you want to verify your session, flag locked local entries, and
        choose a new security PIN?
      </p>
      <ClinicalLiveRegion
        id="pin-reset-error"
        variant="banner"
        politeness="assertive"
        tone="error"
        density="touch"
        :active="Boolean(sessionStore.pinUnlock.error)"
        :persist-attributes="false"
        :message="sessionStore.pinUnlock.error"
        class="error-state pin-error-msg"
      />
      <SiteContactLinks
        id="pin-reset-site-contacts"
        compact
        heading="Site Support"
        region-label="PIN reset study site coordinator contacts"
      />
    </div>

    <form v-else id="pin-unlock-form" @submit.prevent="handlePINUnlockSubmit">
      <p>
        Please enter your numeric security PIN to access the clinical portal and
        decrypt your offline data.
      </p>
      <ClinicalLiveRegion
        id="pin-lockout-banner"
        variant="banner"
        politeness="assertive"
        tone="warning"
        density="touch"
        :active="isLockedOut"
        :persist-attributes="false"
        class="pin-warning-alert"
      >
        <strong>PIN Unlock Paused:</strong> Maximum failed PIN attempts (5 of 5)
        reached. Sign in again to reset your PIN, sign out, or contact your
        study coordinator below.
      </ClinicalLiveRegion>
      <ClinicalLiveRegion
        id="pin-unlock-error"
        variant="banner"
        politeness="assertive"
        tone="error"
        density="touch"
        :active="Boolean(sessionStore.pinUnlock.error)"
        :persist-attributes="false"
        :message="sessionStore.pinUnlock.error"
        class="error-state pin-error-msg"
      />
      <ClinicalLiveRegion
        id="pin-attempts-remaining"
        variant="inline"
        politeness="polite"
        density="touch"
        :active="failedAttempts > 0 && !isLockedOut"
        :persist-attributes="false"
        class="pin-attempts-note"
      >
        Attempts remaining before unlock pause:
        <strong>{{ remainingAttempts }}</strong> of {{ maxAttempts }}
      </ClinicalLiveRegion>
      <div class="form-group mb-12">
        <label for="unlock-pin">Security PIN</label>
        <input
          id="unlock-pin"
          v-model="sessionStore.pinUnlock.pin"
          type="password"
          inputmode="numeric"
          pattern="[0-9]*"
          placeholder="••••"
          :disabled="isLockedOut"
          required
          @keydown.enter.prevent="handlePINUnlockSubmit"
        />
      </div>
    </form>

    <template #footer>
      <template v-if="sessionStore.pinUnlock.confirmingReset">
        <button
          v-if="requiresIdentitySignIn"
          id="btn-pin-reauth-oidc"
          type="button"
          class="btn btn-primary"
          @click="reauthenticateForPINReset"
        >
          Sign In to Reset PIN
        </button>
        <button
          v-else
          id="btn-pin-reset-confirm"
          type="button"
          class="btn btn-primary btn-danger-solid"
          @click="confirmPINReset"
        >
          Clear Local Entries &amp; Reset PIN
        </button>
        <button
          id="btn-pin-reset-cancel"
          type="button"
          class="btn btn-secondary"
          @click="cancelPINReset"
        >
          Cancel
        </button>
        <button
          id="btn-pin-reset-signout"
          type="button"
          class="btn btn-secondary"
          @click="handleSignOut"
        >
          Sign Out
        </button>
      </template>
      <template v-else>
        <div class="modal-recovery-actions">
          <button
            id="btn-pin-unlock-reset"
            type="button"
            class="btn btn-secondary"
            @click="requestPINReset"
          >
            Forgot / Reset PIN
          </button>
          <button
            id="btn-pin-unlock-signout"
            type="button"
            class="btn btn-secondary"
            @click="handleSignOut"
          >
            Sign Out
          </button>
        </div>
        <button
          id="btn-pin-unlock-confirm"
          type="submit"
          form="pin-unlock-form"
          class="btn btn-primary"
          :disabled="isLockedOut"
        >
          Unlock
        </button>
        <div
          class="modal-support-strip"
          style="flex-basis: 100%; width: 100%; margin-top: 8px"
        >
          <SiteContactLinks
            id="pin-unlock-site-contacts"
            compact
            heading="Study Site Coordinator"
            region-label="PIN dialog study site coordinator contacts"
          />
        </div>
      </template>
    </template>
  </ClinicalModal>

  <SignOutConfirmModal
    v-if="sessionStore.pinUnlock.isOpen"
    id="pin-unlock-signout-confirm-modal"
    :open="isSignOutConfirmOpen"
    title="Log Out With Unsaved or Unsent Survey Entries?"
    description="You have unsaved questionnaire drafts or locked offline survey submissions waiting to sync on this device. Logging out now will leave those entries unsent until you sign back in and unlock your PIN."
    stay-label="Stay & Unlock PIN"
    confirm-label="Log Out Anyway"
    @confirm="confirmSignOut"
    @cancel="cancelSignOut"
  />
</template>

<script setup>
import { computed } from "vue";
import { ClinicalLiveRegion, ClinicalModal, SignOutConfirmModal } from "ui";

import {
  MAX_PIN_UNLOCK_ATTEMPTS,
  cancelPINReset,
  confirmPINReset,
  handlePINUnlockSubmit,
  hasVerifiedParticipantIdentity,
  reauthenticateForPINReset,
  requestPINReset,
  usePinModalGuard,
} from "../features/pin.js";
import { useSessionStore } from "../stores/session.js";
import SiteContactLinks from "./SiteContactLinks.vue";

const sessionStore = useSessionStore();

const { isSignOutConfirmOpen, confirmSignOut, cancelSignOut, handleSignOut } =
  usePinModalGuard();

const maxAttempts = computed(
  () => sessionStore.pinUnlock.maxAttempts || MAX_PIN_UNLOCK_ATTEMPTS
);

const failedAttempts = computed(
  () => sessionStore.pinUnlock.failedAttempts || 0
);

const isLockedOut = computed(
  () =>
    Boolean(sessionStore.pinUnlock.isLockedOut) ||
    failedAttempts.value >= maxAttempts.value
);

const remainingAttempts = computed(() =>
  Math.max(0, maxAttempts.value - failedAttempts.value)
);

const requiresIdentitySignIn = computed(() => {
  void sessionStore.session?.token;
  void sessionStore.session?.isOfflineMode;
  void sessionStore.session?.isDemoMode;
  return (
    Boolean(sessionStore.pinUnlock.requiresReauth) ||
    !hasVerifiedParticipantIdentity()
  );
});
</script>
