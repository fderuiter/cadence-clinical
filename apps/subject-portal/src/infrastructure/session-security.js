// Participant session security boundary: compile-time mock-auth gate and
// 15-minute wall-clock idle auto-lock coordinator (BEAC-NFR-702).

export const PORTAL_IDLE_LOCK_MS = 15 * 60 * 1000;

const logoutHooks = new Set();
const vaultUnlockHooks = new Set();

export function registerLogoutHook(fn) {
  if (typeof fn === "function") logoutHooks.add(fn);
}

/**
 * Runs the feature modules' clean-up. `signedOut` is false when the session was
 * only locked, so the same participant may come back to an unfinished request.
 */
export function runLogoutHooks({ signedOut = true } = {}) {
  for (const fn of logoutHooks) {
    try {
      fn({ signedOut });
    } catch (err) {
      console.warn("Logout hook failed:", err);
    }
  }
}

export function registerVaultUnlockHook(fn) {
  if (typeof fn === "function") vaultUnlockHooks.add(fn);
}

export async function runVaultUnlockHooks() {
  for (const fn of vaultUnlockHooks) {
    try {
      await fn();
    } catch (err) {
      console.warn("Vault unlock hook failed:", err);
    }
  }
}

/**
 * Compile-time + runtime guard for storage-based mock auth credentials.
 * Evaluates to `false` in standard production builds (`import.meta.env.PROD` without demo mode),
 * allowing Rollup/Vite to dead-code eliminate mock-auth storage branches.
 */
export function allowStorageMockAuth(env) {
  const resolvedEnv = env !== undefined ? env : import.meta.env;
  if (resolvedEnv?.MODE === "demo" || resolvedEnv?.VITE_DEMO_MODE === "true") {
    return true;
  }
  if (resolvedEnv?.PROD) {
    return false;
  }
  return (
    resolvedEnv?.MODE === "test" ||
    Boolean(typeof window !== "undefined" && window.__MOCK_TEST_ENV__)
  );
}

const IDLE_LOCK_STORAGE_KEY = "cadence.portal.idleLocked";

// Kept in the browser's local storage so that neither a reload nor a new tab gets
// past the lock screen on the strength of a sign-in that the browser remembers.
export function isIdleLockHeld(storage) {
  try {
    return storage?.getItem(IDLE_LOCK_STORAGE_KEY) === "true";
  } catch {
    return false;
  }
}

export function setIdleLockHeld(storage, held) {
  try {
    if (held) storage?.setItem(IDLE_LOCK_STORAGE_KEY, "true");
    else storage?.removeItem(IDLE_LOCK_STORAGE_KEY);
  } catch {
    // The lock screen in this tab still holds.
  }
}

const IDLE_ACTIVITY_EVENTS = ["pointerdown", "keydown", "touchstart", "scroll"];

/**
 * Starts a wall-clock inactivity monitor (default 15 minutes) that flushes
 * drafts and locks the participant session when idle — including immediately
 * upon waking a sleeping or backgrounded tablet (`visibilitychange`).
 */
export function startPortalIdleLock({
  timeoutMs = PORTAL_IDLE_LOCK_MS,
  onIdleLock,
  isSessionActive = () => true,
  now = () => Date.now(),
} = {}) {
  let lastActivityAt = now();
  let timerId = null;
  let stopped = false;
  let locking = false;

  const clearScheduled = () => {
    if (timerId !== null) {
      clearTimeout(timerId);
      timerId = null;
    }
  };

  const triggerLockIfIdle = async () => {
    if (stopped || locking) return false;
    if (!isSessionActive()) {
      scheduleNext();
      return false;
    }
    const elapsed = now() - lastActivityAt;
    if (elapsed < timeoutMs) {
      scheduleNext(Math.max(0, timeoutMs - elapsed));
      return false;
    }
    locking = true;
    clearScheduled();
    try {
      if (typeof onIdleLock === "function") {
        await onIdleLock();
      }
      return true;
    } finally {
      locking = false;
      lastActivityAt = now();
      if (!stopped) {
        scheduleNext();
      }
    }
  };

  const scheduleNext = (delay = timeoutMs) => {
    clearScheduled();
    if (stopped) return;
    timerId = setTimeout(
      () => {
        void triggerLockIfIdle();
      },
      Math.max(0, delay)
    );
  };

  const recordActivity = () => {
    if (stopped) return;
    lastActivityAt = now();
    scheduleNext(timeoutMs);
  };

  const handleVisibilityChange = () => {
    if (
      stopped ||
      typeof document === "undefined" ||
      document.visibilityState !== "visible"
    ) {
      return;
    }
    void triggerLockIfIdle();
  };

  if (typeof window !== "undefined") {
    for (const evt of IDLE_ACTIVITY_EVENTS) {
      window.addEventListener(evt, recordActivity, { passive: true });
    }
  }
  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", handleVisibilityChange);
  }

  scheduleNext(timeoutMs);

  return {
    recordActivity,
    checkNow: triggerLockIfIdle,
    stop() {
      stopped = true;
      clearScheduled();
      if (typeof window !== "undefined") {
        for (const evt of IDLE_ACTIVITY_EVENTS) {
          window.removeEventListener(evt, recordActivity);
        }
      }
      if (typeof document !== "undefined") {
        document.removeEventListener(
          "visibilitychange",
          handleVisibilityChange
        );
      }
    },
  };
}
