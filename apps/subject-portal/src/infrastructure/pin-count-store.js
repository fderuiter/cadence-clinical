// The wrong-PIN count and the last online sign-in, kept in the participant's own
// database (ADR-2360, BEAC-NFR-702).
/** The wrong-PIN count, and the last online sign-in, in a participant's `config`. */
export const PIN_LOCKOUT_KEY = "pin_lockout_state";
export const PIN_SIGN_IN_KEY = "pin_sign_in";

/** Sets of new tries a participant can get in a row without entering the right PIN. */
export const MAX_NEW_PIN_TRY_SETS = 3;

export async function readPinLockoutState(openDatabase, userId) {
  try {
    const db = await openDatabase(userId);
    return await new Promise((resolve, reject) => {
      const tx = db.transaction("config", "readonly");
      const config = tx.objectStore("config");
      const signInReq = config.get(PIN_SIGN_IN_KEY);
      const req = config.get(PIN_LOCKOUT_KEY);
      req.onsuccess = () => {
        const value = req.result?.value;
        resolve({
          failedAttempts:
            typeof value?.failedAttempts === "number"
              ? value.failedAttempts
              : 0,
          isLockedOut: Boolean(value?.isLockedOut),
          lockedAt: value?.lockedAt || null,
          newTrySets: signInReq.result?.value?.newTrySets || 0,
        });
      };
      /* v8 ignore start */
      req.onerror = () => reject(req.error);
      /* v8 ignore stop */
    });
  } catch {
    return {
      failedAttempts: 0,
      isLockedOut: false,
      lockedAt: null,
      newTrySets: 0,
    };
  }
}

export async function writePinLockoutState(openDatabase, lockoutState, userId) {
  const db = await openDatabase(userId);
  return new Promise((resolve, reject) => {
    const tx = db.transaction("config", "readwrite");
    tx.objectStore("config").put({
      key: PIN_LOCKOUT_KEY,
      value: {
        failedAttempts: Number(lockoutState?.failedAttempts) || 0,
        isLockedOut: Boolean(lockoutState?.isLockedOut),
        lockedAt: lockoutState?.lockedAt || null,
      },
    });
    tx.oncomplete = () => resolve();
    /* v8 ignore start */
    tx.onerror = () => reject(tx.error);
    /* v8 ignore stop */
  });
}

/** Starts the count of sets again, inside the caller's transaction. */
function restartNewTrySets(config) {
  const req = config.get(PIN_SIGN_IN_KEY);
  req.onsuccess = () => {
    const value = req.result?.value;
    if (value?.newTrySets) {
      config.put({ key: PIN_SIGN_IN_KEY, value: { ...value, newTrySets: 0 } });
    }
  };
}

/** The right PIN, or a new one, clears the count and the sets of new tries given. */
export async function deletePinLockoutState(openDatabase, userId) {
  try {
    const db = await openDatabase(userId);
    return await new Promise((resolve, reject) => {
      const tx = db.transaction("config", "readwrite");
      const config = tx.objectStore("config");
      config.delete(PIN_LOCKOUT_KEY);
      restartNewTrySets(config);
      tx.oncomplete = () => resolve();
      /* v8 ignore start */
      tx.onerror = () => reject(tx.error);
      /* v8 ignore stop */
    });
  } catch {
    // Ignore cleanup errors when database is unavailable
  }
}
