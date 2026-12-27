// Lazy-loaded 21 CFR Part 11 signature submission orchestrator for ePRO and eConsent.
import { state } from "../stores/state.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import { showToast } from "../widgets/toast.js";
import {
  displayModalOrToastError,
  focusPasswordInput,
  readSignatureInputs,
  validateSubmissionInputs,
} from "./signature-inputs.js";

function resolveConsentMeta() {
  const tpl = state.consentContent || {};
  const versionIndex = tpl.version_index ?? 1;
  return {
    tpl: state.consentContent,
    templateCode: tpl.template_code || tpl.template_id || "ICF-MAIN",
    versionIndex,
    consentRevision: tpl.consent_revision || `v${versionIndex}.0`,
    locale: tpl.locale || tpl.language_code || state.consentLanguage || "en",
  };
}

async function handleConsentSignatureSubmission(ctx) {
  const {
    cleanUsername,
    cleanPassword,
    finalReason,
    errorBanner,
    passwordInput,
    deps,
  } = ctx;
  if (deps.isConsentLivenessExpired()) {
    deps.expireConsentLiveness();
    displayModalOrToastError(
      errorBanner,
      `Signature Verification Rejected: ${deps.livenessExpiredMessage}`
    );
    return;
  }
  const meta = resolveConsentMeta();
  if (deps.isAuthenticatedSession()) {
    state.signatureBusy = true;
    let result;
    try {
      const { submitOnlineConsentSignature } =
        await import("./consent-online-signing.js");
      result = await submitOnlineConsentSignature({
        cleanUsername,
        cleanPassword,
        finalReason,
        ...meta,
        onSuccessClose: deps.closeSignatureModal,
        deps,
      });
    } finally {
      state.signatureBusy = false;
    }
    if (result && !result.ok) {
      displayModalOrToastError(errorBanner, result.message);
      if (result.focusPassword) focusPasswordInput(passwordInput);
    }
    return;
  }
  if (allowUnbackedAction("Electronic consent signature")) {
    const { submitDemoConsentSignature } =
      await import("./consent-online-signing.js");
    await submitDemoConsentSignature({
      cleanUsername,
      finalReason,
      meta,
      onSuccessClose: deps.closeSignatureModal,
      deps,
    });
    return;
  }
  displayModalOrToastError(
    errorBanner,
    "Electronic consent cannot be signed while unauthenticated or when signature verification services are unavailable. Nothing was saved."
  );
  focusPasswordInput(passwordInput);
}

function closeForMissingSurvey(deps) {
  deps.closeSignatureModal();
  showToast("This survey is no longer active. Returning you to My Surveys.", {
    variant: "error",
  });
  deps.showView("view-tasks");
}

// Keeps the signature modal open until the answers are safely in the queue.
async function queueSignedDiary(ctx, submission) {
  const { queueOfflineEproSubmission } =
    await import("./epro-offline-queue.js");
  state.signatureBusy = true;
  let result;
  try {
    result = await queueOfflineEproSubmission({
      ...submission,
      cleanUsername: ctx.cleanUsername,
      finalReason: ctx.finalReason,
      onQueued: ctx.deps.closeSignatureModal,
      deps: ctx.deps,
    });
  } finally {
    state.signatureBusy = false;
  }
  if (!result.ok) {
    displayModalOrToastError(ctx.errorBanner, result.message);
    focusPasswordInput(ctx.passwordInput);
  }
}

async function handleOnlineEproSubmission(ctx) {
  const {
    cleanUsername,
    cleanPassword,
    finalReason,
    errorBanner,
    passwordInput,
    deps,
  } = ctx;
  const active = state.activeQuestionnaire;
  if (!active?.assignment || !active?.instrument) {
    closeForMissingSurvey(deps);
    return;
  }
  const rawAnswers = JSON.parse(JSON.stringify(active.answers));
  state.signatureBusy = true;
  let directOutcome;
  let onlineEpro;
  let directError = null;
  try {
    onlineEpro = await import("./epro-online-signing.js");
    directOutcome = await onlineEpro.submitOnlineEproDirectly({
      username: cleanUsername,
      password: cleanPassword,
      active,
      rawAnswers,
      finalReason,
      deps,
    });
  } catch (err) {
    directError = err;
  } finally {
    state.signatureBusy = false;
  }
  if (directError) {
    displayModalOrToastError(
      errorBanner,
      `Signature Verification Rejected: ${directError.message}`
    );
    focusPasswordInput(passwordInput);
    return;
  }
  if (directOutcome.status === "CONFIRMED") {
    deps.closeSignatureModal();
    await onlineEpro.finalizeConfirmedOnlineEpro({
      active,
      rawAnswers,
      cleanUsername,
      finalReason,
      deviceTimestampUtc: directOutcome.deviceTimestampUtc,
      recordId: directOutcome.response?.recordId ?? null,
      deps,
    });
    return;
  }
  await queueSignedDiary(ctx, {
    active,
    rawAnswers,
    toastMessage:
      "Connection interrupted — diary saved offline; will sync automatically when online.",
    attemptImmediateSync: false,
    priorAttempt: {
      idempotencyKey: directOutcome.idempotencyKey,
      deviceTimestampUtc: directOutcome.deviceTimestampUtc,
    },
  });
}

async function handleEproSignatureSubmission(ctx) {
  const { cleanPassword, errorBanner, passwordInput, deps } = ctx;
  if (state.pendingReconsent) {
    displayModalOrToastError(errorBanner, deps.reconsentEproGateMessage);
    return;
  }
  if (deps.isAuthenticatedSession() && deps.checkOnline()) {
    await handleOnlineEproSubmission(ctx);
    return;
  }
  const active = state.activeQuestionnaire;
  if (!active?.assignment || !active?.instrument) {
    closeForMissingSurvey(deps);
    return;
  }
  const { verifyOfflinePinCredential } =
    await import("./epro-offline-queue.js");
  state.signatureBusy = true;
  let pinResult;
  try {
    pinResult = await verifyOfflinePinCredential({ cleanPassword });
  } finally {
    state.signatureBusy = false;
  }
  if (!pinResult.ok) {
    displayModalOrToastError(errorBanner, pinResult.message);
    focusPasswordInput(passwordInput);
    return;
  }
  await queueSignedDiary(ctx, {
    active,
    rawAnswers: JSON.parse(JSON.stringify(active.answers)),
    toastMessage:
      "Diary signed and queued locally — pending server confirmation before completion.",
    attemptImmediateSync: true,
  });
}

export async function executeSignatureSubmission(submittedPayload, deps) {
  const inputs = readSignatureInputs(submittedPayload);
  state.modalError = "";
  if (inputs.errorBanner) {
    inputs.errorBanner.style.display = "none";
    inputs.errorBanner.setAttribute("role", "status");
    inputs.errorBanner.setAttribute("aria-live", "polite");
  }
  const finalReason = validateSubmissionInputs(
    inputs,
    deps.isAuthenticatedSession
  );
  if (!finalReason) return;
  const handler =
    state.pendingSignableAction === "consent"
      ? handleConsentSignatureSubmission
      : handleEproSignatureSubmission;
  await handler({
    cleanUsername: inputs.username,
    cleanPassword: inputs.password,
    finalReason,
    errorBanner: inputs.errorBanner,
    passwordInput: inputs.passwordInput,
    deps,
  });
}
