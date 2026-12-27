// Shared local persistence and encrypted offline queue helpers for ePRO diary signing.
import { sha256 } from "ui/signing";
import { state } from "../stores/state.js";
import {
  deleteDraft,
  getInMemorySessionKey,
  getWrappedMasterKeyConfig,
  queueSubmission,
  saveAssignmentsToDB,
} from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import { showToast } from "../widgets/toast.js";
import {
  activateMasterKeyInMemory,
  clearFailedPinAttempts,
  hydratePersistedLockout,
  PIN_LOCKOUT_MESSAGE,
  recordFailedPinAttempt,
  unwrapMasterKeyWithPin,
} from "./pin-vault.js";

const PIN_PAUSED_RESULT = Object.freeze({
  ok: false,
  message: `Signature Verification Rejected: ${PIN_LOCKOUT_MESSAGE}`,
});

export async function verifyOfflinePinCredential({ cleanPassword }) {
  const wrappedConfig = await getWrappedMasterKeyConfig(state.session.userId);
  if (!wrappedConfig?.wrappedKey || !wrappedConfig?.salt) {
    if (allowUnbackedAction("Offline ePRO diary signature"))
      return { ok: true };
    return {
      ok: false,
      message:
        "Signature Verification Rejected: Security PIN is not configured on this device. Please sign in online or configure your Security PIN.",
    };
  }
  await hydratePersistedLockout();
  if (state.pinUnlock.isLockedOut) {
    return PIN_PAUSED_RESULT;
  }
  if (!/^\d+$/.test(cleanPassword)) {
    return {
      ok: false,
      message:
        "Signature Verification Rejected: Please enter your numeric Security PIN.",
    };
  }
  let masterKey;
  try {
    masterKey = await unwrapMasterKeyWithPin(cleanPassword, wrappedConfig);
  } catch {
    if (await recordFailedPinAttempt()) {
      return PIN_PAUSED_RESULT;
    }
    return {
      ok: false,
      message: "Signature Verification Rejected: Incorrect Security PIN.",
    };
  }
  if (getInMemorySessionKey()) {
    masterKey.fill(0);
  } else {
    await activateMasterKeyInMemory(masterKey);
  }
  await clearFailedPinAttempts();
  return { ok: true };
}

export function clearDraftPresence(assignmentId) {
  if (!state.draftPresence?.[assignmentId]) return;
  const nextPresence = { ...state.draftPresence };
  delete nextPresence[assignmentId];
  state.draftPresence = nextPresence;
}

export async function tryDeleteDraft(assignmentId) {
  try {
    await deleteDraft(assignmentId);
  } catch (err) {
    console.warn("Could not delete draft on submission:", err);
  }
}

export async function updateAssignmentStatus(assignmentId, patch) {
  const foundAssign = state.assignments.find((a) => a.id === assignmentId);
  if (!foundAssign) return;
  Object.assign(foundAssign, patch);
  try {
    await saveAssignmentsToDB(state.assignments);
  } catch (dbErr) {
    console.warn("Could not persist assignment status:", dbErr);
  }
}

const QUEUE_FAILURE_MESSAGE =
  "Could not queue submission locally. Please try again.";

async function writeSignedDiary(submission) {
  try {
    return await queueSubmission(submission);
  } catch (err) {
    console.error("Failed to write to offline queue IndexedDB:", err);
    const formErr =
      typeof document !== "undefined"
        ? document.getElementById("questionnaire-form-error")
        : null;
    if (formErr) {
      formErr.textContent = QUEUE_FAILURE_MESSAGE;
      formErr.style.display = "block";
    }
    showToast(QUEUE_FAILURE_MESSAGE, { variant: "error" });
    return null;
  }
}

/**
 * Saves a signed diary to the encrypted queue. `priorAttempt` carries the
 * idempotency key and timestamp of an online attempt whose outcome is unknown.
 * `onQueued` runs only once the answers are on disk. Returns
 * `{ ok: false, message }`, with the survey still open, when they are not.
 */
export async function queueOfflineEproSubmission({
  active,
  rawAnswers,
  cleanUsername,
  finalReason,
  toastMessage,
  attemptImmediateSync,
  priorAttempt = null,
  onQueued,
  deps,
}) {
  const {
    isAuthenticatedSession,
    logAuditRecord,
    renderCompliance,
    renderTasks,
    showView,
    syncOfflineQueue,
  } = deps;
  const queuedItem = await writeSignedDiary({
    subject_id: state.session.userId || cleanUsername,
    diary_id: active.instrument.id,
    assignment_id: active.assignment.id,
    answers: rawAnswers,
    change_reason: finalReason,
    username: cleanUsername,
    idempotency_key: priorAttempt?.idempotencyKey,
    device_timestamp: priorAttempt?.deviceTimestampUtc,
  });
  if (!queuedItem) return { ok: false, message: QUEUE_FAILURE_MESSAGE };
  onQueued?.();

  await tryDeleteDraft(active.assignment.id);
  const answersSha256 = await sha256(JSON.stringify(rawAnswers ?? {}));
  await logAuditRecord(
    "EPRO_SUBMIT",
    {
      diary_id: active.instrument.id,
      assignment_id: active.assignment.id,
      sequence_number: queuedItem.sequence_number,
      answer_count: Object.keys(rawAnswers || {}).length,
      answers_sha256: answersSha256,
    },
    `Verified Electronic Signature: "${cleanUsername}" with statement "${finalReason}"`
  );
  clearDraftPresence(active.assignment.id);
  await updateAssignmentStatus(active.assignment.id, {
    status: "PENDING_SYNC",
    has_draft: false,
    queued_at: queuedItem.device_timestamp,
  });
  state.activeQuestionnaire = null;
  showToast(toastMessage);
  renderTasks();
  renderCompliance();
  showView("view-tasks");
  if (attemptImmediateSync) {
    await syncOfflineQueue(false, {
      autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
    });
  }
  return { ok: true };
}
