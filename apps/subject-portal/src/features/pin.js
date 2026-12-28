// Local security PIN that wraps the offline database master key in memory (ADR-2360),
// with 5-attempt consecutive lockout cap and identity-verified OIDC reset.
import { deriveKeyFromPIN, encryptAESGCM } from "ui/signing";
import { useSignOutGuard } from "ui/composables";
import { nextTick } from "vue";

import { isAuthenticatedSession } from "../api/client.js";
import { state } from "../stores/state.js";
import {
  flagLockedEntriesForPinReset,
  getInMemorySessionKey,
  getWrappedMasterKeyConfig,
  saveWrappedMasterKeyConfig,
} from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { logAuditRecord } from "./audit.js";
import {
  hasUnsavedOrUnsyncedLocalData,
  login,
  logout,
  prepareSignOutGuardState,
} from "./auth.js";
import { hasMockStorageToken } from "./auth-storage.js";
import {
  activateMasterKeyInMemory,
  clearFailedPinAttempts,
  consumePendingOidcResetFlag,
  hydrateEncryptedOfflineVault,
  hydratePersistedLockout,
  markPendingOidcReset,
  NEW_PIN_TRIES_REQUEST_KEY,
  PIN_LOCKOUT_MESSAGE,
  recordFailedPinAttempt,
  resetPinUnlockState,
  unwrapMasterKeyWithPin,
} from "./pin-vault.js";
import { maskParticipantIdentifier } from "./site-support.js";
import { syncOfflineQueue } from "./sync.js";
import { checkOnline, refreshSyncViews } from "./sync-status.js";

export const MIN_PIN_LENGTH = 6;
export { MAX_PIN_UNLOCK_ATTEMPTS } from "./pin-vault.js";
export const PENDING_OIDC_PIN_RESET_KEY = "oidc_pending_pin_reset";

function tabStorage() {
  return typeof sessionStorage !== "undefined" ? sessionStorage : null;
}

function consumePendingReset() {
  return consumePendingOidcResetFlag(
    PENDING_OIDC_PIN_RESET_KEY,
    tabStorage(),
    state.session.userId
  );
}

let pendingResetMasterKey = null;

export function clearPendingResetMasterKey() {
  if (pendingResetMasterKey instanceof Uint8Array) {
    pendingResetMasterKey.fill(0);
  }
  pendingResetMasterKey = null;
}

export function hasVerifiedParticipantIdentity() {
  if (isAuthenticatedSession() || isDemoModeActive()) return true;
  if (state.session.isOfflineMode || !state.session.userId) return false;
  return hasMockStorageToken({
    session: typeof sessionStorage !== "undefined" ? sessionStorage : null,
    local: typeof localStorage !== "undefined" ? localStorage : null,
  });
}

/** Whether a paused PIN can still get new tries from an online sign-in. */
export function canSignInForNewTries() {
  return (
    state.pinUnlock.isLockedOut &&
    !state.pinUnlock.newTriesSpent &&
    !isDemoModeActive()
  );
}

function focusPinUnlockEntry() {
  nextTick(() => {
    const targetId = !state.pinUnlock.isLockedOut
      ? "unlock-pin"
      : canSignInForNewTries()
        ? "btn-pin-sign-in-new-tries"
        : "btn-pin-unlock-reset";
    document.getElementById(targetId)?.focus();
  });
}

/** Sends the participant to sign in with their password for a new set of tries. */
export async function signInForNewTries() {
  if (!checkOnline()) {
    state.pinUnlock.error =
      "You are offline. Connect to the internet, then sign in to get new tries.";
    return;
  }
  state.pinUnlock.error = "";
  markPendingOidcReset(
    NEW_PIN_TRIES_REQUEST_KEY,
    tabStorage(),
    state.session.userId
  );
  await login();
  state.pinUnlock.error = state.authError;
}

export async function checkPINWrapper() {
  const isVaultOpen = Boolean(getInMemorySessionKey());
  if (
    hasVerifiedParticipantIdentity() &&
    consumePendingReset() &&
    !isVaultOpen
  ) {
    await confirmPINReset();
    return;
  }

  if (isVaultOpen) {
    state.pinUnlock.isOpen = false;
    state.pinUnlock.confirmingReset = false;
    state.pinSetup.isOpen = false;
    return;
  }

  const config = await getWrappedMasterKeyConfig();
  if (config.wrappedKey) {
    await hydratePersistedLockout();
    state.pinSetup.isOpen = false;
    state.pinUnlock.confirmingReset = false;
    state.pinUnlock.isOpen = true;
    focusPinUnlockEntry();
  } else if (
    isAuthenticatedSession() ||
    (!isDemoModeActive() && Boolean(state.session.userId))
  ) {
    state.pinUnlock.isOpen = false;
    state.pinSetup.isOpen = true;
    nextTick(() => {
      const el = document.getElementById("setup-pin");
      if (el) el.focus();
    });
  }
}

export async function handlePINSetupSubmit() {
  const pin = state.pinSetup.pin;
  const confirmPin = state.pinSetup.confirmPin;

  if (!pin || !confirmPin) {
    state.pinSetup.error = "Please fill in both PIN fields.";
    return;
  }

  if (pin !== confirmPin) {
    state.pinSetup.error = "PINs do not match.";
    return;
  }

  if (!/^\d+$/.test(pin)) {
    state.pinSetup.error = "PIN must be numeric-only.";
    return;
  }

  if (pin.length < MIN_PIN_LENGTH) {
    state.pinSetup.error = `Security PIN must be at least ${MIN_PIN_LENGTH} numeric digits.`;
    return;
  }

  try {
    const masterKey =
      pendingResetMasterKey ||
      globalThis.crypto.getRandomValues(new Uint8Array(32));
    const salt = globalThis.crypto.getRandomValues(new Uint8Array(16));
    const kwk = await deriveKeyFromPIN(pin, salt);
    const wrappedPayload = { masterKey: Array.from(masterKey) };
    let wrappedKeyStr;
    try {
      wrappedKeyStr = await encryptAESGCM(wrappedPayload, kwk);
    } finally {
      kwk.fill(0);
      wrappedPayload.masterKey.fill(0);
    }
    await saveWrappedMasterKeyConfig(wrappedKeyStr, salt);
    await clearFailedPinAttempts();
    pendingResetMasterKey = null;
    await activateMasterKeyInMemory(masterKey);
    state.pinSetup.isOpen = false;
    state.pinSetup.error = "";
    await hydrateEncryptedOfflineVault();
    await refreshSyncViews();
  } catch (err) {
    state.pinSetup.error = `Error setting up PIN: ${err.message}`;
  } finally {
    state.pinSetup.pin = "";
    state.pinSetup.confirmPin = "";
    const el1 = document.getElementById("setup-pin");
    if (el1) el1.value = "";
    const el2 = document.getElementById("confirm-setup-pin");
    if (el2) el2.value = "";
  }
}

function showPinLockout() {
  state.pinUnlock.isLockedOut = true;
  state.pinUnlock.error = PIN_LOCKOUT_MESSAGE;
  focusPinUnlockEntry();
}

async function openVaultWithPin(pin, config) {
  let masterKey;
  try {
    masterKey = await unwrapMasterKeyWithPin(pin, config);
  } catch {
    if (await recordFailedPinAttempt()) {
      showPinLockout();
    } else {
      state.pinUnlock.error = "Incorrect security PIN. Access denied.";
    }
    return false;
  }
  await activateMasterKeyInMemory(masterKey);
  await clearFailedPinAttempts();
  // The participant remembered the PIN, so an earlier reset request is withdrawn.
  consumePendingReset();
  state.pinUnlock.isOpen = false;
  state.pinUnlock.confirmingReset = false;
  state.pinUnlock.error = "";
  return true;
}

export async function handlePINUnlockSubmit() {
  // Taken and cleared before the first await, so that a PIN typed while this one is
  // being checked is not wiped with it.
  const pin = state.pinUnlock.pin;
  state.pinUnlock.pin = "";
  // Another tab, or an offline signature, may have used up attempts since.
  await hydratePersistedLockout();
  if (state.pinUnlock.isLockedOut) {
    showPinLockout();
    return;
  }

  state.pinUnlock.gotNewTries = false;
  if (!pin) {
    state.pinUnlock.error = "Please enter your security PIN.";
    return;
  }

  try {
    const config = await getWrappedMasterKeyConfig();
    if (!config.wrappedKey || !config.salt) {
      state.pinUnlock.error = "No wrapped master key configured.";
      return;
    }
    if (!(await openVaultWithPin(pin, config))) {
      return;
    }

    await hydrateEncryptedOfflineVault();
    const unlockedSnapshot = await refreshSyncViews();
    if (checkOnline()) {
      await syncOfflineQueue(false, {
        autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
        initialSubmissions: unlockedSnapshot,
      });
    }
  } catch (err) {
    // The PIN itself is judged in openVaultWithPin; anything else is not a wrong PIN.
    console.warn("Could not finish unlocking the offline vault:", err);
    if (!getInMemorySessionKey()) {
      state.pinUnlock.error =
        "We could not unlock your saved answers just now. Please try again.";
    }
  }
}

export function requestPINReset() {
  state.pinUnlock.error = "";
  state.pinUnlock.confirmingReset = true;
  state.pinUnlock.requiresReauth = !hasVerifiedParticipantIdentity();
  nextTick(() => {
    const primaryId = state.pinUnlock.requiresReauth
      ? "btn-pin-reauth-oidc"
      : "btn-pin-reset-confirm";
    const targetBtn =
      document.getElementById(primaryId) ||
      document.getElementById("btn-pin-reset-cancel");
    if (targetBtn) targetBtn.focus();
  });
}

export function cancelPINReset() {
  consumePendingReset();
  state.pinUnlock.confirmingReset = false;
  state.pinUnlock.error = "";
  focusPinUnlockEntry();
}

export async function reauthenticateForPINReset() {
  const requestedBy = state.session.userId;
  markPendingOidcReset(PENDING_OIDC_PIN_RESET_KEY, tabStorage(), requestedBy);

  await login();

  if (!hasVerifiedParticipantIdentity()) {
    // A sign-in that could not start must not leave a reset waiting.
    if (state.authError) consumePendingReset();
    return;
  }

  consumePendingReset();
  if (state.session.userId === requestedBy) {
    await confirmPINReset();
    return;
  }

  // Someone else signed in: their own saved answers were never up for reset.
  resetPinUnlockState();
  await checkPINWrapper();
}

export async function confirmPINReset() {
  if (!hasVerifiedParticipantIdentity()) {
    state.pinUnlock.requiresReauth = true;
    state.pinUnlock.error =
      "Identity verification required. Please sign in with your participant account to reset your security PIN.";
    await reauthenticateForPINReset();
    return;
  }

  consumePendingReset();

  const userId = state.session.userId;
  // Generate a fresh 256-bit local master key for the upcoming PIN setup
  clearPendingResetMasterKey();
  pendingResetMasterKey = globalThis.crypto.getRandomValues(new Uint8Array(32));

  const { flaggedCount } = await flagLockedEntriesForPinReset(userId);

  resetPinUnlockState();
  state.draftPresence = {};
  for (const assign of state.assignments || []) {
    if (assign) assign.has_draft = false;
  }

  await logAuditRecord(
    "PIN_WRAPPER_RESET",
    {
      subject_id: maskParticipantIdentifier(userId) || "authenticated",
      flagged_entries: flaggedCount,
      new_key_generated: true,
    },
    "Participant verified identity, generated a new local master key, and flagged locked offline entries without clinical PII."
  );

  await refreshSyncViews();

  state.pinSetup.error = "";
  state.pinSetup.pin = "";
  state.pinSetup.confirmPin = "";
  state.pinSetup.isOpen = true;
  nextTick(() => {
    const setupInput = document.getElementById("setup-pin");
    if (setupInput) setupInput.focus();
  });
}

export function usePinModalGuard(_modalRef, _options = {}) {
  const {
    isConfirmOpen: isSignOutConfirmOpen,
    requestSignOut,
    confirmSignOut,
    cancelSignOut,
  } = useSignOutGuard({
    flushExternalDrafts: prepareSignOutGuardState,
    hasExternalDrafts: hasUnsavedOrUnsyncedLocalData,
    onConfirmSignOut: () => logout({ confirmed: true }),
  });

  function handleSignOut() {
    return requestSignOut();
  }

  return {
    isSignOutConfirmOpen,
    confirmSignOut,
    cancelSignOut,
    handleSignOut,
  };
}
