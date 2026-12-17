// Encrypted offline vault hydration and persisted PIN lockout helpers (BEAC-NFR-701, BEAC-NFR-702).
import { runVaultUnlockHooks } from "../infrastructure/session-security.js";
import { state } from "../stores/state.js";
import {
  getAssignmentsFromDB,
  getInstrumentsFromDB,
  getPinLockoutState,
  saveAssignmentsToDB,
  saveInstrumentsToDB,
  savePinLockoutState,
} from "../sync-queue.js";

export const PIN_LOCKOUT_MESSAGE =
  "Too many failed PIN attempts (5 of 5). PIN unlock is paused — please sign in to reset your PIN, sign out, or contact your study site.";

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

export async function hydratePersistedLockout(maxAttempts) {
  const lockout = await getPinLockoutState();
  state.pinUnlock.failedAttempts = Math.max(
    state.pinUnlock.failedAttempts || 0,
    lockout.failedAttempts || 0
  );
  state.pinUnlock.isLockedOut =
    Boolean(lockout.isLockedOut) ||
    state.pinUnlock.failedAttempts >= maxAttempts;
  if (state.pinUnlock.isLockedOut && !state.pinUnlock.error) {
    state.pinUnlock.error = PIN_LOCKOUT_MESSAGE;
  }
}

export async function persistPinLockoutAttempt(failedAttempts, maxAttempts) {
  const lockedOut = failedAttempts >= maxAttempts;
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

export function consumePendingOidcResetFlag(key, storage) {
  try {
    if (storage?.getItem(key) === "true") {
      storage.removeItem(key);
      return true;
    }
  } catch {
    // Ignore storage restrictions
  }
  return false;
}
