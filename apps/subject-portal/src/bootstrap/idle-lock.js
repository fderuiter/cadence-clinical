// 15-minute wall-clock idle lock lifecycle for the participant portal (BEAC-NFR-702).
import { isAuthenticatedSession } from "../api/client.js";
import { lockIdleSession } from "../features/auth.js";
import { checkPINWrapper } from "../features/pin.js";
import { flushActiveQuestionnaireDraft } from "../features/questionnaire.js";
import { closeSignatureModal } from "../features/signature.js";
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
  let draftSaved = false;
  try {
    draftSaved = await flushActiveQuestionnaireDraft({ clearActive: false });
  } catch (err) {
    console.warn("Could not flush active draft before idle lock:", err);
  }
  const hasOpenAnswers = Object.values(
    state.activeQuestionnaire?.answers || {}
  ).some((value) => value !== "" && value !== null && value !== undefined);
  // A half-typed PIN or password must not wait behind the lock.
  closeSignatureModal();
  clearInMemoryKey();
  const config = await getWrappedMasterKeyConfig().catch(() => ({
    wrappedKey: null,
  }));
  if (config?.wrappedKey) {
    await checkPINWrapper();
  } else {
    lockIdleSession({ lostUnsavedAnswers: hasOpenAnswers && !draftSaved });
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
        !state.idleLock.isOpen
      ),
    onIdleLock: handlePortalIdleLock,
  });
  return activeIdleLockController;
}
