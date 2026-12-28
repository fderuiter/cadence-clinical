// Encrypted offline vault hydration, the shared PIN attempt cap, and the PIN reset
// marker (BEAC-NFR-701, BEAC-NFR-702).
import { decryptAESGCM, deriveKeyFromPIN } from "ui/signing";

import { MAX_NEW_PIN_TRY_SETS } from "../infrastructure/pin-count-store.js";
import { runVaultUnlockHooks } from "../infrastructure/session-security.js";
import { state } from "../stores/state.js";
import {
  clearPinLockoutState,
  createNonExtractableCryptoKey,
  getAssignmentsFromDB,
  getInstrumentsFromDB,
  getPinLockoutState,
  saveAssignmentsToDB,
  saveInstrumentsToDB,
  savePinLockoutState,
  setInMemorySessionKey,
} from "../sync-queue.js";

export const MAX_PIN_UNLOCK_ATTEMPTS = 5;

/** Set in this tab while the participant is away signing in for new tries. */
export const NEW_PIN_TRIES_REQUEST_KEY = "pin_new_tries_requested";

/** What a paused PIN tells the participant, depending on what is left to try. */
export const pinLockoutMessage = () =>
  `Too many failed PIN attempts (5 of 5). PIN unlock is paused. ${state.pinUnlock.newTriesSpent ? "Please" : "Sign in again when you are online, or"} contact your study site.`;

async function syncAssignmentsVault() {
  if (Array.isArray(state.assignments) && state.assignments.length > 0) {
    await saveAssignmentsToDB(state.assignments);
    return;
  }
  const cached = await getAssignmentsFromDB();
  if (Array.isArray(cached) && cached.length > 0) {
    state.assignments = cached;
  }
}

async function syncInstrumentsVault() {
  const loaded = Object.values(state.instruments || {});
  if (loaded.length > 0) {
    await saveInstrumentsToDB(loaded);
    return;
  }
  const cached = await getInstrumentsFromDB();
  if (!Array.isArray(cached) || cached.length === 0) return;
  const next = { ...(state.instruments || {}) };
  for (const inst of cached) {
    if (inst?.id) next[inst.id] = inst;
  }
  state.instruments = next;
}

export async function hydrateEncryptedOfflineVault() {
  try {
    await syncAssignmentsVault();
    await syncInstrumentsVault();
    await runVaultUnlockHooks();
  } catch (err) {
    console.warn("Could not hydrate encrypted offline vault:", err);
  }
}

export async function hydratePersistedLockout() {
  const lockout = await getPinLockoutState();
  const { pinUnlock } = state;
  pinUnlock.newTriesSpent = lockout.newTrySets >= MAX_NEW_PIN_TRY_SETS;
  pinUnlock.failedAttempts = Math.max(
    pinUnlock.failedAttempts || 0,
    lockout.failedAttempts || 0
  );
  pinUnlock.isLockedOut =
    Boolean(lockout.isLockedOut) ||
    pinUnlock.failedAttempts >= MAX_PIN_UNLOCK_ATTEMPTS;
  if (pinUnlock.isLockedOut && !pinUnlock.error) {
    pinUnlock.error = pinLockoutMessage();
  }
}

/**
 * Counts one wrong PIN against the cap that unlocking and offline signing share,
 * and returns whether the PIN is now paused.
 */
export async function recordFailedPinAttempt() {
  state.pinUnlock.failedAttempts = (state.pinUnlock.failedAttempts || 0) + 1;
  const failedAttempts = state.pinUnlock.failedAttempts;
  const lockedOut = failedAttempts >= MAX_PIN_UNLOCK_ATTEMPTS;
  if (lockedOut) {
    state.pinUnlock.isLockedOut = true;
  }
  try {
    await savePinLockoutState({
      failedAttempts,
      isLockedOut: lockedOut,
      lockedAt: lockedOut ? new Date().toISOString() : null,
    });
  } catch (persistErr) {
    console.warn("Could not persist PIN lockout state:", persistErr);
  }
  return lockedOut;
}

const NO_FAILED_ATTEMPTS = {
  failedAttempts: 0,
  isLockedOut: false,
  newTriesSpent: false,
  gotNewTries: false,
  requiresReauth: false,
};

export async function clearFailedPinAttempts() {
  await clearPinLockoutState();
  Object.assign(state.pinUnlock, NO_FAILED_ATTEMPTS);
}

/**
 * Forgets the PIN screens' in-memory state. Failed attempts and a pending reset
 * belong to one participant, so they must not follow the device to the next one;
 * the count that matters is reloaded from that participant's own database.
 */
export function resetPinUnlockState() {
  Object.assign(state.pinUnlock, {
    isOpen: false,
    pin: "",
    error: "",
    confirmingReset: false,
    ...NO_FAILED_ATTEMPTS,
  });
}

/** Unwraps the raw master key. Rejects when the PIN is wrong. */
export async function unwrapMasterKeyWithPin(pin, { wrappedKey, salt }) {
  const kwk = await deriveKeyFromPIN(pin, salt);
  let decrypted;
  try {
    decrypted = await decryptAESGCM(wrappedKey, kwk);
  } finally {
    kwk.fill(0);
  }
  const masterKey = new Uint8Array(decrypted.masterKey);
  if (Array.isArray(decrypted.masterKey)) {
    decrypted.masterKey.fill(0);
  }
  return masterKey;
}

export async function activateMasterKeyInMemory(rawMasterKey) {
  let cryptoKey = null;
  try {
    cryptoKey = await createNonExtractableCryptoKey(rawMasterKey);
  } finally {
    if (rawMasterKey instanceof Uint8Array && cryptoKey !== rawMasterKey) {
      rawMasterKey.fill(0);
    }
  }
  setInMemorySessionKey(cryptoKey);
  return cryptoKey;
}

/** Remembers across the sign-in redirect which participant asked for a PIN reset. */
export function markPendingOidcReset(key, storage, userId) {
  try {
    if (userId) storage?.setItem(key, userId);
  } catch {
    // Ignore storage restrictions
  }
}

/**
 * Removes the pending PIN reset marker and returns whether it was left by this
 * participant. A reset erases unsent answers, so a marker that is stale or was
 * left by someone else is dropped without acting on it.
 */
export function consumePendingOidcResetFlag(key, storage, userId) {
  try {
    const requestedBy = storage?.getItem(key);
    if (requestedBy === null || requestedBy === undefined) return false;
    storage.removeItem(key);
    return Boolean(userId) && requestedBy === userId;
  } catch {
    // Ignore storage restrictions
  }
  return false;
}
