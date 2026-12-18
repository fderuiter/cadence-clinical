// Shared local persistence and encrypted offline queue helpers for ePRO diary signing.
import { decryptAESGCM, deriveKeyFromPIN, sha256 } from "ui/signing";
import { state } from "../stores/state.js";
import {
  createNonExtractableCryptoKey,
  deleteDraft,
  getInMemorySessionKey,
  getWrappedMasterKeyConfig,
  queueSubmission,
  saveAssignmentsToDB,
  setInMemorySessionKey,
} from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import { showToast } from "../widgets/toast.js";

async function hydrateSessionKeyFromDecrypted(decrypted) {
  const masterKey = decrypted?.masterKey;
  if (!getInMemorySessionKey() && masterKey) {
    const rawMasterKey = new Uint8Array(masterKey);
    if (Array.isArray(masterKey)) masterKey.fill(0);
    const cryptoKey = await createNonExtractableCryptoKey(rawMasterKey);
    if (rawMasterKey instanceof Uint8Array && cryptoKey !== rawMasterKey) {
      rawMasterKey.fill(0);
    }
    setInMemorySessionKey(cryptoKey);
  } else if (Array.isArray(masterKey)) {
    masterKey.fill(0);
  }
}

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
  if (!/^\d+$/.test(cleanPassword)) {
    return {
      ok: false,
      message:
        "Signature Verification Rejected: Please enter your numeric Security PIN.",
    };
  }
  try {
    const kwk = await deriveKeyFromPIN(cleanPassword, wrappedConfig.salt);
    let decrypted;
    try {
      decrypted = await decryptAESGCM(wrappedConfig.wrappedKey, kwk);
    } finally {
      if (kwk instanceof Uint8Array) kwk.fill(0);
    }
    await hydrateSessionKeyFromDecrypted(decrypted);
    return { ok: true };
  } catch {
    return {
      ok: false,
      message: "Signature Verification Rejected: Incorrect Security PIN.",
    };
  }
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

export async function queueOfflineEproSubmission({
  active,
  rawAnswers,
  cleanUsername,
  finalReason,
  toastMessage,
  attemptImmediateSync,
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
  let queuedItem;
  try {
    queuedItem = await queueSubmission({
      subject_id: state.session.userId || cleanUsername,
      diary_id: active.instrument.id,
      assignment_id: active.assignment.id,
      answers: rawAnswers,
      change_reason: finalReason,
      username: cleanUsername,
    });
  } catch (err) {
    console.error("Failed to write to offline queue IndexedDB:", err);
    const formErr =
      typeof document !== "undefined"
        ? document.getElementById("questionnaire-form-error")
        : null;
    const queueErrMsg = "Could not queue submission locally. Please try again.";
    if (formErr) {
      formErr.textContent = queueErrMsg;
      formErr.style.display = "block";
    }
    showToast(queueErrMsg, { variant: "error" });
    return;
  }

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
}
