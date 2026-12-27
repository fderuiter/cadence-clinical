<template>
  <ClinicalModal
    id="portal-idle-lock-modal"
    :is-open="sessionStore.idleLock.isOpen"
    :teleport="false"
    :dismissible="false"
    :close-on-backdrop="false"
    :show-close="false"
    dialog-class="portal-modal"
    footer-class="modal-footer-between"
    aria-labelledby="idle-lock-title"
    initial-focus="#btn-idle-lock-signin"
  >
    <template #header>
      <h2 id="idle-lock-title" class="modal-title">Locked for Your Privacy</h2>
    </template>

    <p id="idle-lock-message">
      We locked this device after 15 minutes without activity. Please sign in
      again to continue.
    </p>
    <div
      v-if="sessionStore.idleLock.lostUnsavedAnswers"
      id="idle-lock-unsaved"
      class="pin-warning-alert"
      role="alert"
    >
      The survey you had open could not be saved, because this device has no
      security PIN yet. Please answer it again after you sign in.
    </div>
    <div
      v-if="sessionStore.authError && signInFailed"
      id="idle-lock-error"
      class="error-state pin-error-msg"
      role="status"
      aria-live="polite"
    >
      {{ sessionStore.authError }}
    </div>

    <template #footer>
      <button
        id="btn-idle-lock-signout"
        type="button"
        class="btn btn-secondary"
        @click="logout({ confirmed: true })"
      >
        Sign Out
      </button>
      <button
        id="btn-idle-lock-signin"
        type="button"
        class="btn btn-primary"
        @click="signInAgain"
      >
        Sign In Again
      </button>
      <div
        class="modal-support-strip"
        style="flex-basis: 100%; width: 100%; margin-top: 8px"
      >
        <SiteContactLinks
          id="idle-lock-site-contacts"
          compact
          heading="Study Site Coordinator"
          region-label="Lock screen study site coordinator contacts"
        />
      </div>
    </template>
  </ClinicalModal>
</template>

<script setup lang="ts">
import { ref } from "vue";
import { ClinicalModal } from "ui/components";

import { login, logout } from "../features/auth.js";
import { useSessionStore } from "../stores/session.js";
import SiteContactLinks from "./SiteContactLinks.vue";

const sessionStore = useSessionStore();
const signInFailed = ref(false);

async function signInAgain() {
  signInFailed.value = false;
  await login();
  signInFailed.value = Boolean(sessionStore.authError);
}
</script>
