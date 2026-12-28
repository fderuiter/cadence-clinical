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
      <p
        v-if="canGetNewTries"
        id="pin-reset-alternative"
        class="pin-reset-prompt"
      >
        If you may still remember your PIN, cancel and sign in for new tries
        first. That keeps your unsent answers.
      </p>
      <p v-if="requiresIdentitySignIn" class="pin-reset-prompt">
        Please sign in with your participant account to verify your identity
        before setting a new security PIN, or contact your study site for
        assistance.
      </p>
      <p v-else class="pin-reset-prompt">
        Do you want to verify your session, flag locked local entries, and
        choose a new security PIN?
      </p>
      <div
        v-if="sessionStore.pinUnlock.error"
        id="pin-reset-error"
        class="error-state pin-error-msg"
        role="status"
        aria-live="polite"
      >
        {{ sessionStore.pinUnlock.error }}
      </div>
      <SiteContactLinks
        id="pin-reset-site-contacts"
        compact
        heading="Site Support"
        region-label="PIN reset study site coordinator contacts"
      />
    </div>

    <!-- The body can scroll, so a paused PIN needs something in it to focus. -->
    <form v-else id="pin-unlock-form" @submit.prevent="handlePINUnlockSubmit">
      <p v-if="!isLockedOut">
        Please enter your numeric security PIN to access the clinical portal and
        decrypt your offline data.
      </p>
      <div
        v-else
        id="pin-lockout-banner"
        :tabindex="canGetNewTries ? undefined : 0"
        class="pin-warning-alert"
        role="alert"
      >
        <strong>PIN Unlock Paused:</strong> Maximum failed PIN attempts (5 of 5)
        reached.
        <template v-if="canGetNewTries">
          Sign in again with your password to get {{ maxAttempts }} new tries.
          Your unsent answers stay on this device.
        </template>
        <template v-else>
          Contact your study coordinator below before you reset your PIN. A
          reset clears the answers you have not sent.
        </template>
      </div>
      <p
        v-if="sessionStore.pinUnlock.gotNewTries"
        id="pin-new-tries"
        role="status"
        aria-live="polite"
      >
        You have {{ maxAttempts }} new tries. Your unsent answers are still
        saved on this device.
      </p>
      <div
        v-if="sessionStore.pinUnlock.error"
        id="pin-unlock-error"
        class="error-state pin-error-msg"
        role="status"
        aria-live="polite"
      >
        {{ sessionStore.pinUnlock.error }}
      </div>
      <div v-if="canGetNewTries" class="form-group mb-12">
        <button
          id="btn-pin-sign-in-new-tries"
          type="button"
          class="btn btn-primary"
          @click="signInForNewTries"
        >
          Sign In for New Tries
        </button>
      </div>
      <p
        v-if="failedAttempts > 0 && !isLockedOut"
        id="pin-attempts-remaining"
        class="pin-attempts-note"
        aria-live="polite"
      >
        Attempts remaining before unlock pause:
        <strong>{{ remainingAttempts }}</strong> of {{ maxAttempts }}
      </p>
      <div class="form-group mb-12">
        <label for="unlock-pin">Security PIN</label>
        <input
          id="unlock-pin"
          v-model="sessionStore.pinUnlock.pin"
          type="password"
          inputmode="numeric"
          pattern="[0-9]*"
          placeholder="••••••"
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
import { ClinicalModal, SignOutConfirmModal } from "ui/components";

import {
  MAX_PIN_UNLOCK_ATTEMPTS,
  canSignInForNewTries,
  cancelPINReset,
  confirmPINReset,
  handlePINUnlockSubmit,
  hasVerifiedParticipantIdentity,
  reauthenticateForPINReset,
  requestPINReset,
  signInForNewTries,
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

const canGetNewTries = computed(() => canSignInForNewTries());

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
