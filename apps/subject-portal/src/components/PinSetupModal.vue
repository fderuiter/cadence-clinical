<template>
  <ClinicalModal
    id="portal-pin-setup-modal"
    :is-open="sessionStore.pinSetup.isOpen"
    :teleport="false"
    :dismissible="false"
    :close-on-backdrop="false"
    :show-close="false"
    dialog-class="portal-modal"
    footer-class="modal-footer-between"
    aria-labelledby="pin-setup-title"
    initial-focus="#setup-pin"
  >
    <template #header>
      <h2 id="pin-setup-title" class="modal-title">Configure Security PIN</h2>
    </template>

    <form id="pin-setup-form" @submit.prevent="handlePINSetupSubmit">
      <p>
        Choose a numeric security PIN to keep your saved survey answers private
        on this device, even when you are offline.
      </p>
      <div
        v-if="sessionStore.pinSetup.error"
        class="error-state pin-error-msg"
        role="status"
        aria-live="polite"
      >
        {{ sessionStore.pinSetup.error }}
      </div>
      <div class="form-group mb-12">
        <label for="setup-pin">Choose Numeric PIN</label>
        <input
          id="setup-pin"
          v-model="sessionStore.pinSetup.pin"
          type="password"
          inputmode="numeric"
          pattern="[0-9]*"
          placeholder="••••"
          required
        />
      </div>
      <div class="form-group mb-12">
        <label for="confirm-setup-pin">Confirm Numeric PIN</label>
        <input
          id="confirm-setup-pin"
          v-model="sessionStore.pinSetup.confirmPin"
          type="password"
          inputmode="numeric"
          pattern="[0-9]*"
          placeholder="••••"
          required
        />
      </div>
    </form>

    <template #footer>
      <button
        id="btn-pin-setup-signout"
        type="button"
        class="btn btn-secondary"
        @click="handleSignOut"
      >
        Sign Out
      </button>
      <button
        id="btn-pin-setup-confirm"
        type="submit"
        form="pin-setup-form"
        class="btn btn-primary"
      >
        Save and Configure
      </button>
      <div
        class="modal-support-strip"
        style="flex-basis: 100%; width: 100%; margin-top: 8px"
      >
        <SiteContactLinks
          id="pin-setup-site-contacts"
          compact
          heading="Study Site Coordinator"
          region-label="PIN setup study site coordinator contacts"
        />
      </div>
    </template>
  </ClinicalModal>

  <SignOutConfirmModal
    v-if="sessionStore.pinSetup.isOpen"
    id="pin-setup-signout-confirm-modal"
    :open="isSignOutConfirmOpen"
    :restore-focus="restoreSignOutFocus"
    fallback-focus="#btn-pin-setup-signout"
    title="Log Out With Unsaved or Unsent Survey Entries?"
    description="You have unsaved questionnaire drafts or unsent offline survey submissions on this device. Logging out before configuring your PIN will leave pending entries unsent."
    stay-label="Stay & Configure PIN"
    confirm-label="Log Out Anyway"
    @confirm="confirmSignOut"
    @cancel="cancelSignOut"
  />
</template>

<script setup>
import { ClinicalModal, SignOutConfirmModal } from "ui";

import { handlePINSetupSubmit, usePinModalGuard } from "../features/pin.js";
import { useSessionStore } from "../stores/session.js";
import SiteContactLinks from "./SiteContactLinks.vue";

const sessionStore = useSessionStore();

const {
  isSignOutConfirmOpen,
  signOutTriggerRef,
  confirmSignOut,
  cancelSignOut,
  handleSignOut,
} = usePinModalGuard();

function restoreSignOutFocus() {
  return signOutTriggerRef.value;
}
</script>
