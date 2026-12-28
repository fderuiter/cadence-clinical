// New PIN tries after an online sign-in (ADR-2360, BEAC-NFR-702). The sign-in gives
// tries back. It never opens the vault: only the PIN unwraps the key. Loaded only
// when a sign-in has succeeded, so it stays out of the cold-boot bundle.
import { extractAssignedStudies } from "ui/scope";

import {
  MAX_NEW_PIN_TRY_SETS,
  PIN_LOCKOUT_KEY,
  PIN_SIGN_IN_KEY,
} from "../infrastructure/pin-count-store.js";
import { state } from "../stores/state.js";
import { openDatabase } from "../sync-queue.js";
import {
  consumePendingOidcResetFlag,
  MAX_PIN_UNLOCK_ATTEMPTS,
  NEW_PIN_TRIES_REQUEST_KEY,
} from "./pin-vault.js";

/**
 * Longest time between entering the password and the token that reports it. The
 * identity provider's sign-in code expires within a minute; an open session's
 * token reports a password entered long before.
 */
const FRESH_SIGN_IN_SECONDS = 120;

/**
 * Whether the participant entered their password for this sign-in, in the study
 * their answers were saved in. Both times come from the identity provider, so the
 * device's clock has no say. `previous` is the last sign-in this device recorded for
 * the participant; without one there is nothing to be newer than.
 */
function isFreshSignIn(previous, { authTime, issuedAt, studies }) {
  if (!previous) return false;
  const passwordAge = issuedAt - authTime;
  return (
    authTime > previous.authTime &&
    passwordAge >= 0 &&
    passwordAge <= FRESH_SIGN_IN_SECONDS &&
    (previous.studyId ? studies.includes(previous.studyId) : !studies.length)
  );
}

/** Decides whether a sign-in gives new tries, and what to remember of it. */
function judgeSignIn(previous, signIn, isLockedOut) {
  const { authTime, issuedAt, studies } = signIn;
  if (!Number.isFinite(authTime) || !Number.isFinite(issuedAt)) return {};
  const last = previous || { authTime, newTrySets: 0 };
  const givesTries =
    isLockedOut &&
    last.newTrySets < MAX_NEW_PIN_TRY_SETS &&
    isFreshSignIn(previous, signIn);
  // While the PIN is paused the study stays the one the answers were saved in.
  const keepsStudy = isLockedOut && previous;
  return {
    givesTries,
    record: {
      authTime: Math.max(authTime, last.authTime),
      studyId: keepsStudy ? previous.studyId : (studies[0] ?? null),
      newTrySets: last.newTrySets + (givesTries ? 1 : 0),
    },
  };
}

/**
 * Records a sign-in and applies its outcome in one transaction, so that two tabs
 * can't both spend it. Returns whether it gave new tries.
 */
async function applySignIn(userId, signIn) {
  const db = await openDatabase(userId);
  return new Promise((resolve, reject) => {
    const tx = db.transaction("config", "readwrite");
    const config = tx.objectStore("config");
    const lockoutReq = config.get(PIN_LOCKOUT_KEY);
    const signInReq = config.get(PIN_SIGN_IN_KEY);
    let gaveTries = false;
    signInReq.onsuccess = () => {
      const lockout = lockoutReq.result?.value;
      const { givesTries, record } = judgeSignIn(
        signInReq.result?.value,
        signIn,
        Boolean(lockout?.isLockedOut) ||
          lockout?.failedAttempts >= MAX_PIN_UNLOCK_ATTEMPTS
      );
      if (record) config.put({ key: PIN_SIGN_IN_KEY, value: record });
      if (givesTries) config.delete(PIN_LOCKOUT_KEY);
      gaveTries = Boolean(givesTries);
    };
    tx.oncomplete = () => resolve(gaveTries);
    /* v8 ignore start */
    tx.onerror = () => reject(tx.error);
    tx.onabort = () => reject(tx.error);
    /* v8 ignore stop */
  });
}

/**
 * Applies the sign-in the portal just started with to the participant's PIN count,
 * and tells the participant what it did. Any failure leaves the PIN paused.
 */
export async function noteOnlineSignIn(keycloak, userId, tabStorage) {
  const requested = consumePendingOidcResetFlag(
    NEW_PIN_TRIES_REQUEST_KEY,
    tabStorage,
    userId
  );
  const claims = keycloak.idTokenParsed || {};
  const gaveTries = await applySignIn(userId, {
    authTime: claims.auth_time,
    issuedAt: claims.iat,
    studies: extractAssignedStudies(keycloak.tokenParsed || {}).assignedStudies,
  });
  if (gaveTries) {
    Object.assign(state.pinUnlock, {
      failedAttempts: 0,
      isLockedOut: false,
      gotNewTries: true,
      error: "",
    });
  } else if (requested) {
    state.pinUnlock.error =
      "That sign-in did not give you new tries. Enter your password when asked, or contact your study site.";
  }
}
