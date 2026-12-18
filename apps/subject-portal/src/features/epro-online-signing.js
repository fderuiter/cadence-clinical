// Participant-edge direct online ePRO signing with strictly in-memory X-Sig-Token.
import { sha256 } from "ui/signing";
import { state } from "../stores/state.js";
import { demoNowIso } from "../utils/demoMode.js";
import { showToast } from "../widgets/toast.js";
import {
  ensureLiveParticipantScope,
  resolveConsentStudyKey,
} from "./consent-edge.js";
import {
  clearDraftPresence,
  queueOfflineEproSubmission,
  tryDeleteDraft,
  updateAssignmentStatus,
} from "./epro-offline-queue.js";

export { queueOfflineEproSubmission };

export const BEACON_EPRO_SEMANTIC_ACTION = "beacon.epro.submit";

const CONFIRMED_OUTCOMES = new Set(["ACCEPTED", "CREATED", "DUPLICATE_REPLAY"]);
const NON_TRANSIENT_HTTP_STATUSES = new Set([400, 401, 403, 404, 409, 422]);
const TRANSIENT_MSG_RE =
  /network|failed to fetch|offline|timeout|abort|load failed|http error 5\d\d/i;

export function isTransientEproSubmissionError(err) {
  if (!err) return false;
  const status = Number(err.status ?? err.statusCode);
  if (Number.isFinite(status) && status > 0) {
    if (NON_TRANSIENT_HTTP_STATUSES.has(status)) return false;
    return status >= 500 || status === 408 || status === 429;
  }
  const msg = String(err.message || "");
  if (/http error (400|401|403|404|409|422)\b/i.test(msg)) return false;
  return err.name === "TypeError" || TRANSIENT_MSG_RE.test(msg);
}

export function isConfirmedOnlineEproResponse(res) {
  if (!res || typeof res !== "object") return false;
  if (res.error || res.persisted === false || res.succeeded === false) {
    return false;
  }
  const outcome = String(res.outcome || res.status || "").toUpperCase();
  return res.accepted === true || CONFIRMED_OUTCOMES.has(outcome);
}

async function resolveEproStudyKey(dispatchApi) {
  const scope = await ensureLiveParticipantScope(dispatchApi, {
    requireSite: false,
  });
  if (scope.ok && scope.studyKey) return scope.studyKey;
  const fallbackStudy = resolveConsentStudyKey();
  if (fallbackStudy) return fallbackStudy;
  const err = new Error(
    scope.message ||
      "Study scope is incomplete. Please sign in again or contact your study coordinator."
  );
  err.status = 400;
  throw err;
}

function applyStipendBalances(disburseRes) {
  if (!disburseRes || typeof disburseRes !== "object") return;
  for (const key of [
    "currentBalance",
    "current_balance",
    "new_balance",
    "NewBalance",
  ]) {
    if (typeof disburseRes[key] === "number") {
      state.walletBalance = disburseRes[key];
      break;
    }
  }
  const lifetime =
    disburseRes.lifetimeStipends ?? disburseRes.lifetime_stipends;
  if (typeof lifetime === "number") state.lifetimeStipends = lifetime;
}

async function disburseDirectEproStipend({
  active,
  cleanUsername,
  dispatchApi,
  isAuthenticatedSession,
}) {
  if (!isAuthenticatedSession()) return;
  try {
    const targetSubjectId = state.session.userId || cleanUsername;
    const disburseRes = await dispatchApi(
      "payments/participant/me/diary-stipend",
      {
        method: "POST",
        body: JSON.stringify({
          studyId: state.session.studyId || state.walletStudyId || undefined,
          siteId: state.session.siteId || state.walletSiteId || undefined,
          assignmentId: active.assignment.id,
          diaryId: active.instrument.id,
          idempotencyKey: `direct_${active.assignment.id}_${targetSubjectId}`,
        }),
        change_reason:
          "Credit protocol stipend for confirmed direct online ePRO diary",
      }
    );
    applyStipendBalances(disburseRes);
  } catch {
    // Non-blocking: confirmed ePRO submission remains persisted.
  }
}

function buildDirectEproPayload(
  username,
  active,
  rawAnswers,
  idempotencyKey,
  deviceTimestampUtc
) {
  return {
    participantKey: state.session.userId || username,
    diaryId: active.instrument.id,
    idempotencyKey,
    consentRevision: state.consentContent?.consent_revision || "v1.0",
    deviceTimestampUtc,
    answersJson: JSON.stringify(rawAnswers ?? {}),
    offlineSyncMarkersJson: JSON.stringify({
      assignment_id: active.assignment.id,
      submission_mode: "DIRECT_ONLINE",
    }),
  };
}

export async function submitOnlineEproDirectly({
  username,
  password,
  active,
  rawAnswers,
  finalReason,
  deps,
}) {
  const { dispatchApi, requestStepUpSignature, endpoint } = deps;
  const studyKey = await resolveEproStudyKey(dispatchApi);
  const eproActionPath = `/api/v1/participant/studies/${encodeURIComponent(studyKey)}/epro/submissions`;
  const tokenResponse = await requestStepUpSignature(
    {
      username,
      password,
      action: eproActionPath,
      semanticAction: BEACON_EPRO_SEMANTIC_ACTION,
    },
    { endpoint }
  );

  const tokenHolder = { value: tokenResponse.sig_token };
  const deviceTimestampUtc = demoNowIso();
  const idempotencyKey = `epro-${active.assignment.id}-${Date.now()}`;
  const requestBody = buildDirectEproPayload(
    username,
    active,
    rawAnswers,
    idempotencyKey,
    deviceTimestampUtc
  );

  try {
    const response = await dispatchApi(eproActionPath.replace(/^\/+/, ""), {
      method: "POST",
      body: JSON.stringify(requestBody),
      change_reason: finalReason,
      headers: { "X-Sig-Token": tokenHolder.value },
    });
    if (!isConfirmedOnlineEproResponse(response)) {
      const err = new Error(
        response?.detail ||
          response?.denialDetail ||
          "Server did not confirm ePRO submission persistence."
      );
      err.status = response?.statusCode || 503;
      throw err;
    }
    return {
      status: "CONFIRMED",
      response,
      deviceTimestampUtc,
      idempotencyKey,
    };
  } catch (err) {
    if (isTransientEproSubmissionError(err)) {
      return {
        status: "TRANSIENT_FALLBACK",
        error: err,
        deviceTimestampUtc,
        idempotencyKey,
      };
    }
    throw err;
  } finally {
    tokenHolder.value = null;
  }
}

export async function finalizeConfirmedOnlineEpro({
  active,
  rawAnswers,
  cleanUsername,
  finalReason,
  deviceTimestampUtc,
  recordId,
  deps,
}) {
  const {
    dispatchApi,
    isAuthenticatedSession,
    logAuditRecord,
    renderCompliance,
    renderTasks,
    showView,
  } = deps;
  await tryDeleteDraft(active.assignment.id);
  const answersSha256 = await sha256(JSON.stringify(rawAnswers ?? {}));
  await logAuditRecord(
    "EPRO_SUBMIT",
    {
      diary_id: active.instrument.id,
      assignment_id: active.assignment.id,
      answer_count: Object.keys(rawAnswers || {}).length,
      answers_sha256: answersSha256,
      record_id: recordId,
      semantic_action: BEACON_EPRO_SEMANTIC_ACTION,
    },
    `Verified Electronic Signature: "${cleanUsername}" with statement "${finalReason}"`
  );
  clearDraftPresence(active.assignment.id);
  await updateAssignmentStatus(active.assignment.id, {
    status: "COMPLETED",
    has_draft: false,
    submitted_at: deviceTimestampUtc,
  });
  state.activeQuestionnaire = null;
  showToast("Diary signed and submitted to your study record.");
  renderTasks();
  renderCompliance();
  showView("view-tasks");
  await disburseDirectEproStipend({
    active,
    cleanUsername,
    dispatchApi,
    isAuthenticatedSession,
  });
}
