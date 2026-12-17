// 15-minute wall-clock idle lock lifecycle for the participant portal (BEAC-NFR-702).
import { isAuthenticatedSession } from "../api/client.js";
import { expirePortalSession } from "../features/auth.js";
import { checkPINWrapper } from "../features/pin.js";
import { flushActiveQuestionnaireDraft } from "../features/questionnaire.js";
import {
  PORTAL_IDLE_LOCK_MS,
  startPortalIdleLock,
} from "../infrastructure/session-security.js";
import { state } from "../stores/state.js";
import { clearInMemoryKey, getWrappedMasterKeyConfig } from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";

let activeIdleLockController = null;

export function stopPortalIdleLock() {
  if (activeIdleLockController) {
    activeIdleLockController.stop();
    activeIdleLockController = null;
  }
}

export async function handlePortalIdleLock() {
  try {
    await flushActiveQuestionnaireDraft({ clearActive: false });
  } catch (err) {
    console.warn("Could not flush active draft before idle lock:", err);
  }
  clearInMemoryKey();
  const config = await getWrappedMasterKeyConfig().catch(() => ({
    wrappedKey: null,
  }));
  if (config?.wrappedKey) {
    await checkPINWrapper();
  } else {
    expirePortalSession({
      message:
        "Your session was locked after 15 minutes of inactivity. Sign in again to continue — your local survey drafts remain saved on this device.",
    });
  }
}

export function initPortalIdleLock() {
  stopPortalIdleLock();
  activeIdleLockController = startPortalIdleLock({
    timeoutMs: PORTAL_IDLE_LOCK_MS,
    isSessionActive: () =>
      Boolean(
        !isDemoModeActive() &&
        (isAuthenticatedSession() || state.session.userId) &&
        !state.pinUnlock.isOpen &&
        !state.pinSetup.isOpen
      ),
    onIdleLock: handlePortalIdleLock,
  });
  return activeIdleLockController;
}
