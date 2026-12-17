// 21 CFR Part 11 electronic signature modal for ePRO and eConsent.
import {
  getFocusableElements,
  getTopActiveModalContainer,
  handoffFocus,
  hasActiveModalFocusTrap,
  requiresCustomSignatureReason,
  resolveSignatureReason,
  trapTabFocus,
} from "ui";
import { dispatchApi, isAuthenticatedSession } from "../api/client.js";
import {
  PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
  requestStepUpSignature,
} from "../api/signatureVerification.js";
import { state } from "../stores/state.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import { showToast } from "../widgets/toast.js";
import { logAuditRecord } from "./audit.js";
import { renderCompliance } from "./compliance.js";
import {
  LIVENESS_EXPIRED_MESSAGE,
  expireConsentLiveness,
  isConsentLivenessExpired,
  loadConsentDetails,
} from "./consent.js";
import { showView } from "./navigation.js";
import { syncOfflineQueue } from "./sync.js";
import { checkOnline } from "./sync-status.js";
import { renderTasks } from "./tasks.js";

const RECONSENT_EPRO_GATE_MESSAGE =
  "Action required: Please review and sign your updated study consent form before signing or submitting surveys.";

let signatureTrapBound = false;
let signatureTrapWindowOnly = false;
let pendingSignatureRestoreTarget = null;

function isEligiblePortalRestoreCandidate(el) {
  if (!el || typeof el.focus !== "function") return false;
  if (el.isConnected === false || el.disabled) return false;
  if (el.getAttribute?.("aria-disabled") === "true") return false;
  if (el.closest?.(".portal-view:not(.active)")) return false;
  let current = el;
  while (current && current.nodeType === 1) {
    if (current.hidden === true || current.hasAttribute?.("hidden")) {
      return false;
    }
    if (
      current.style?.display === "none" ||
      current.style?.visibility === "hidden"
    ) {
      return false;
    }
    current = current.parentElement;
  }
  return true;
}

export function resolveSignatureRestoreTarget() {
  return isEligiblePortalRestoreCandidate(pendingSignatureRestoreTarget)
    ? pendingSignatureRestoreTarget
    : null;
}

const PORTAL_SIGNATURE_FALLBACK_SELECTORS = [
  () =>
    state.currentView === "view-consent" && state.consentSigned
      ? document.getElementById("consent-signed-heading")
      : null,
  () => document.querySelector(".portal-view.active .view-header h1"),
  () => document.querySelector(".portal-view.active h1"),
  () => document.querySelector(".portal-view.active .view-header h2"),
  () => document.querySelector(".portal-view.active h2"),
  "#main-content",
];

export function resolveSignatureFallbackTarget() {
  if (typeof document === "undefined") return null;
  for (const candidate of PORTAL_SIGNATURE_FALLBACK_SELECTORS) {
    const el =
      typeof candidate === "function"
        ? candidate()
        : document.querySelector(candidate);
    if (!canSynchronouslyRestoreTarget(el)) continue;
    const tag = String(el.tagName || "").toUpperCase();
    if (
      !["BUTTON", "INPUT", "SELECT", "TEXTAREA", "SUMMARY"].includes(tag) &&
      !(tag === "A" && el.hasAttribute?.("href")) &&
      !el.hasAttribute?.("tabindex")
    ) {
      el.setAttribute("tabindex", "-1");
    }
    return el;
  }
  return null;
}

function handleSignatureModalKeydown(event) {
  if (!state.signatureModalOpen || event.defaultPrevented) return;
  const modal =
    typeof document !== "undefined"
      ? document.getElementById("portal-sign-modal")
      : null;
  if (!modal) return;
  const topModal = getTopActiveModalContainer();
  if (topModal && topModal !== modal) {
    return;
  }
  if (event.key === "Tab") {
    trapTabFocus(event, modal);
  } else if (event.key === "Escape") {
    event.preventDefault();
    closeSignatureModal();
  }
}

function attachSignatureModalTrap(windowOnly = false) {
  if (signatureTrapBound) return;
  if (!windowOnly && typeof document !== "undefined") {
    document.addEventListener("keydown", handleSignatureModalKeydown);
  }
  if (typeof window !== "undefined") {
    window.addEventListener("keydown", handleSignatureModalKeydown);
  }
  signatureTrapBound = true;
  signatureTrapWindowOnly = windowOnly;
}

function detachSignatureModalTrap() {
  if (!signatureTrapBound) return;
  if (!signatureTrapWindowOnly && typeof document !== "undefined") {
    document.removeEventListener("keydown", handleSignatureModalKeydown);
  }
  if (typeof window !== "undefined") {
    window.removeEventListener("keydown", handleSignatureModalKeydown);
  }
  signatureTrapBound = false;
  signatureTrapWindowOnly = false;
}

function isManagedByClinicalModal(modal) {
  return Boolean(modal?.classList?.contains("clinical-modal-dialog"));
}

// Submit with 21 CFR PIN / Account Password signature validation
export function openSignatureModal(actionType = "epro") {
  const normalizedAction = actionType === "consent" ? "consent" : "epro";
  if (normalizedAction === "epro" && state.pendingReconsent) {
    const formErr =
      typeof document !== "undefined"
        ? document.getElementById("questionnaire-form-error")
        : null;
    if (formErr) {
      formErr.setAttribute("role", "alert");
      formErr.setAttribute("aria-live", "assertive");
      formErr.textContent = RECONSENT_EPRO_GATE_MESSAGE;
      formErr.style.display = "block";
    }
    showToast(RECONSENT_EPRO_GATE_MESSAGE, { variant: "error" });
    return;
  }
  if (
    state.currentView === "view-questionnaire" &&
    normalizedAction !== "consent" &&
    (!state.activeQuestionnaire?.assignment ||
      !state.activeQuestionnaire?.instrument)
  ) {
    showToast("This survey is no longer open. Returning you to My Surveys.", {
      variant: "error",
    });
    showView("view-tasks");
    return;
  }
  if (normalizedAction === "consent" && isConsentLivenessExpired()) {
    expireConsentLiveness();
    showToast(LIVENESS_EXPIRED_MESSAGE, { variant: "error" });
    return;
  }

  state.pendingSignableAction = normalizedAction;
  state.modalError = "";
  state.signatureBusy = false;
  if (typeof document !== "undefined") {
    state.previouslyFocusedElement = document.activeElement;
  }
  const legacyUsernameEl =
    typeof document !== "undefined"
      ? document.getElementById("sign-username")
      : null;
  if (legacyUsernameEl) {
    legacyUsernameEl.value = state.session.userId || "";
  }
  const legacyPasswordEl =
    typeof document !== "undefined"
      ? document.getElementById("sign-password")
      : null;
  if (legacyPasswordEl) {
    legacyPasswordEl.value = "";
  }

  const reasonSelect =
    typeof document !== "undefined"
      ? document.getElementById("sign-reason")
      : null;
  const modalHeader =
    typeof document !== "undefined"
      ? document.getElementById("portal-modal-title")
      : null;
  const errorBanner =
    typeof document !== "undefined"
      ? document.getElementById("modal-error-banner")
      : null;
  if (errorBanner) {
    errorBanner.style.display = "none";
    errorBanner.setAttribute("role", "status");
    errorBanner.setAttribute("aria-live", "polite");
  }

  if (normalizedAction === "consent") {
    if (modalHeader)
      modalHeader.textContent = "eConsent Electronic Signature Required";
    if (reasonSelect) {
      reasonSelect.innerHTML = `
      <option value="Enrollment Confirmation and Consent">Enrollment Confirmation and Consent</option>
      <option value="Re-consent on amended protocol version">Re-consent on amended protocol version</option>
      <option value="Other">Other (specify below)</option>
    `;
      reasonSelect.value = "Enrollment Confirmation and Consent";
    }
  } else {
    if (modalHeader) modalHeader.textContent = "Electronic Signature Required";
    if (reasonSelect) {
      reasonSelect.innerHTML = `
      <option value="Initial Questionnaire Completion">Initial Questionnaire Completion</option>
      <option value="Correction of previous entry">Correction of previous entry</option>
      <option value="Requested update by study coordinator">Requested update by study coordinator</option>
      <option value="Acknowledge important reminder">Acknowledge important reminder</option>
      <option value="Other">Other (specify below)</option>
    `;
      reasonSelect.value = "Initial Questionnaire Completion";
    }
  }

  const modal = document.getElementById("portal-sign-modal");
  const managedByClinicalModal = isManagedByClinicalModal(modal);
  if (modal) {
    modal.style.display = "flex";
    const backdrop = modal.closest?.(".clinical-modal-backdrop");
    if (backdrop) {
      backdrop.classList.remove("is-closed");
      if (
        typeof HTMLElement !== "undefined" &&
        "inert" in HTMLElement.prototype
      ) {
        backdrop.inert = false;
      }
      backdrop.removeAttribute("inert");
      backdrop.removeAttribute("aria-hidden");
    }
    if (
      typeof HTMLElement !== "undefined" &&
      "inert" in HTMLElement.prototype
    ) {
      modal.inert = false;
    }
    modal.removeAttribute("inert");
    modal.removeAttribute("aria-hidden");
    modal.setAttribute("aria-modal", "true");
  }
  pendingSignatureRestoreTarget = isEligiblePortalRestoreCandidate(
    state.initiatingButton
  )
    ? state.initiatingButton
    : isEligiblePortalRestoreCandidate(state.previouslyFocusedElement)
      ? state.previouslyFocusedElement
      : null;
  state.signatureModalOpen = true;
  attachSignatureModalTrap(managedByClinicalModal);

  // Ensure initial focus lands synchronously inside the modal even before Vue microtask flush
  if (modal && !modal.contains(document.activeElement)) {
    const focusableElements = getFocusableElements(modal);
    if (focusableElements.length > 0) {
      focusableElements[0].focus();
    }
  }
}

function canSynchronouslyRestoreTarget(el) {
  if (!isEligiblePortalRestoreCandidate(el)) return false;
  if (el.closest?.("[inert]")) return false;
  let current = el;
  while (current && current.nodeType === 1) {
    if (current.inert || current.getAttribute?.("aria-hidden") === "true") {
      return false;
    }
    current = current.parentElement;
  }
  return true;
}

export function closeSignatureModal() {
  detachSignatureModalTrap();
  state.modalError = "";
  state.signatureBusy = false;
  // Credential hygiene: clear PIN / password from DOM immediately on cancel or Escape
  const passwordEl =
    typeof document !== "undefined"
      ? document.getElementById("sign-password") ||
        document.getElementById("sig-password")
      : null;
  if (passwordEl) passwordEl.value = "";
  const modalEl =
    typeof document !== "undefined"
      ? document.getElementById("portal-sign-modal")
      : null;
  const managedByClinicalModal = isManagedByClinicalModal(modalEl);
  const wasOpen =
    Boolean(state.signatureModalOpen) ||
    Boolean(
      modalEl && modalEl.style.display && modalEl.style.display !== "none"
    );
  if (modalEl) {
    modalEl.style.display = "none";
    if (!managedByClinicalModal) {
      if (
        typeof HTMLElement !== "undefined" &&
        "inert" in HTMLElement.prototype
      ) {
        modalEl.inert = true;
      }
      modalEl.setAttribute("inert", "");
      modalEl.setAttribute("aria-hidden", "true");
      modalEl.removeAttribute("aria-modal");
    }
  }
  if (!wasOpen) {
    state.signatureModalOpen = false;
    return;
  }

  const initiatingTarget = state.initiatingButton;
  const fallbackPrevTarget = state.previouslyFocusedElement;
  state.initiatingButton = null;
  state.previouslyFocusedElement = null;

  const restoreCandidate = isEligiblePortalRestoreCandidate(initiatingTarget)
    ? initiatingTarget
    : isEligiblePortalRestoreCandidate(fallbackPrevTarget)
      ? fallbackPrevTarget
      : null;

  pendingSignatureRestoreTarget = restoreCandidate;
  state.signatureModalOpen = false;

  const otherModalActive = hasActiveModalFocusTrap({
    excludeElement: modalEl,
  });

  if (managedByClinicalModal) {
    if (!hasActiveModalFocusTrap()) {
      if (canSynchronouslyRestoreTarget(restoreCandidate)) {
        restoreCandidate.focus();
      } else if (!otherModalActive) {
        void handoffFocus(PORTAL_SIGNATURE_FALLBACK_SELECTORS);
      }
    } else if (!restoreCandidate && !otherModalActive) {
      void handoffFocus(PORTAL_SIGNATURE_FALLBACK_SELECTORS);
    }
    return;
  }

  if (otherModalActive) {
    return;
  }

  if (canSynchronouslyRestoreTarget(restoreCandidate)) {
    restoreCandidate.focus();
    return;
  }

  pendingSignatureRestoreTarget = null;
  void handoffFocus(PORTAL_SIGNATURE_FALLBACK_SELECTORS);
}

function displayModalOrToastError(errorBanner, message) {
  state.modalError = message;
  if (errorBanner) {
    errorBanner.setAttribute("role", "alert");
    errorBanner.setAttribute("aria-live", "assertive");
    errorBanner.textContent = message;
    errorBanner.style.display = "block";
  } else if (!state.signatureModalOpen) {
    showToast(message, { variant: "error" });
  }
}

function isStructuredSignaturePayload(candidate) {
  return Boolean(
    candidate &&
    typeof candidate === "object" &&
    !(typeof Event !== "undefined" && candidate instanceof Event) &&
    typeof candidate.password === "string"
  );
}

function getFirstDomEl(...ids) {
  if (typeof document === "undefined") return null;
  for (const id of ids) {
    const el = document.getElementById(id);
    if (el) return el;
  }
  return null;
}

function readSignatureInputs(submittedPayload) {
  const errorBanner = getFirstDomEl("modal-error-banner");
  if (isStructuredSignaturePayload(submittedPayload)) {
    return {
      usernameInput: null,
      passwordInput: getFirstDomEl("sig-password"),
      username: String(
        submittedPayload.username || state.session.userId || ""
      ).trim(),
      password: submittedPayload.password,
      reasonSelect: String(
        submittedPayload.meaningCode || submittedPayload.meaningLabel || ""
      ),
      reasonCustom: String(submittedPayload.customReason || "").trim(),
      errorBanner,
    };
  }

  const usernameInput = getFirstDomEl("sign-username");
  const passwordInput = getFirstDomEl("sign-password", "sig-password");
  const reasonEl = getFirstDomEl("sign-reason", "sig-reason");
  const customEl = getFirstDomEl("sign-reason-custom", "sig-reason-custom");
  return {
    usernameInput,
    passwordInput,
    username: String(
      usernameInput ? usernameInput.value : state.session.userId || ""
    ).trim(),
    password: passwordInput ? passwordInput.value : "",
    reasonSelect: reasonEl ? reasonEl.value : "",
    reasonCustom: customEl ? customEl.value.trim() : "",
    errorBanner,
  };
}

function focusPasswordInput(passwordInput) {
  if (!passwordInput) return;
  passwordInput.disabled = false;
  if (typeof passwordInput.focus === "function") {
    passwordInput.focus();
  }
}

function resolveConsentTemplateMeta() {
  const tpl = state.consentContent || {};
  const templateCode = tpl.template_code || tpl.template_id || "ICF-MAIN";
  const versionIndex = tpl.version_index ?? 1;
  const consentRevision = tpl.consent_revision || `v${versionIndex}.0`;
  const locale =
    tpl.locale || tpl.language_code || state.consentLanguage || "en";
  return {
    tpl: state.consentContent,
    templateCode,
    versionIndex,
    consentRevision,
    locale,
  };
}

async function handleConsentSignatureSubmission({
  cleanUsername,
  cleanPassword,
  finalReason,
  errorBanner,
  passwordInput,
}) {
  if (isConsentLivenessExpired()) {
    expireConsentLiveness();
    displayModalOrToastError(
      errorBanner,
      `Signature Verification Rejected: ${LIVENESS_EXPIRED_MESSAGE}`
    );
    return;
  }

  const meta = resolveConsentTemplateMeta();
  if (isAuthenticatedSession()) {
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
        onSuccessClose: closeSignatureModal,
        deps: {
          dispatchApi,
          requestStepUpSignature,
          endpoint: PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
          logAuditRecord,
          expireConsentLiveness,
          isConsentLivenessExpired,
          loadConsentDetails,
          livenessExpiredMessage: LIVENESS_EXPIRED_MESSAGE,
        },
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
      onSuccessClose: closeSignatureModal,
      deps: { logAuditRecord, loadConsentDetails },
    });
    return;
  }

  displayModalOrToastError(
    errorBanner,
    "Electronic consent cannot be signed while unauthenticated or when signature verification services are unavailable. Nothing was saved."
  );
  focusPasswordInput(passwordInput);
}

async function handleOnlineEproSubmission({
  cleanUsername,
  cleanPassword,
  finalReason,
  errorBanner,
  passwordInput,
  eproDeps,
}) {
  const active = state.activeQuestionnaire;
  if (!active?.assignment || !active?.instrument) {
    closeSignatureModal();
    showToast("This survey is no longer active. Returning you to My Surveys.", {
      variant: "error",
    });
    showView("view-tasks");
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
      deps: {
        ...eproDeps,
        requestStepUpSignature,
        endpoint: PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
      },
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

  closeSignatureModal();

  if (directOutcome.status === "CONFIRMED") {
    await onlineEpro.finalizeConfirmedOnlineEpro({
      active,
      rawAnswers,
      cleanUsername,
      finalReason,
      deviceTimestampUtc: directOutcome.deviceTimestampUtc,
      recordId: directOutcome.response?.recordId ?? null,
      deps: eproDeps,
    });
    return;
  }

  await onlineEpro.queueOfflineEproSubmission({
    active,
    rawAnswers,
    cleanUsername,
    finalReason,
    toastMessage:
      "Connection interrupted — diary saved securely offline. Please re-sign and sync when online.",
    attemptImmediateSync: false,
    deps: eproDeps,
  });
}

async function handleEproSignatureSubmission({
  cleanUsername,
  cleanPassword,
  finalReason,
  errorBanner,
  passwordInput,
}) {
  if (state.pendingReconsent) {
    displayModalOrToastError(errorBanner, RECONSENT_EPRO_GATE_MESSAGE);
    return;
  }

  const eproDeps = {
    dispatchApi,
    isAuthenticatedSession,
    logAuditRecord,
    renderCompliance,
    renderTasks,
    showView,
    syncOfflineQueue,
  };

  if (isAuthenticatedSession() && checkOnline()) {
    await handleOnlineEproSubmission({
      cleanUsername,
      cleanPassword,
      finalReason,
      errorBanner,
      passwordInput,
      eproDeps,
    });
    return;
  }

  const { verifyOfflinePinCredential, queueOfflineEproSubmission } =
    await import("./epro-offline-queue.js");
  const pinResult = await verifyOfflinePinCredential({ cleanPassword });
  if (!pinResult.ok) {
    displayModalOrToastError(errorBanner, pinResult.message);
    focusPasswordInput(passwordInput);
    return;
  }

  closeSignatureModal();

  const active = state.activeQuestionnaire;
  if (!active?.assignment || !active?.instrument) {
    showToast("This survey is no longer active. Returning you to My Surveys.", {
      variant: "error",
    });
    showView("view-tasks");
    return;
  }

  const rawAnswers = JSON.parse(JSON.stringify(active.answers));
  await queueOfflineEproSubmission({
    active,
    rawAnswers,
    cleanUsername,
    finalReason,
    toastMessage:
      "Diary signed and queued locally — pending server confirmation before completion.",
    attemptImmediateSync: true,
    deps: eproDeps,
  });
}

export async function verifyAndSubmitSignature(submittedPayload) {
  const {
    usernameInput,
    passwordInput,
    username,
    password,
    reasonSelect,
    reasonCustom,
    errorBanner,
  } = readSignatureInputs(submittedPayload);

  state.modalError = "";
  if (errorBanner) {
    errorBanner.style.display = "none";
    errorBanner.setAttribute("role", "status");
    errorBanner.setAttribute("aria-live", "polite");
  }

  if (!username || !password) {
    displayModalOrToastError(
      errorBanner,
      "Please enter both User ID and Security PIN/Password to sign."
    );
    if (!username && typeof usernameInput?.focus === "function") {
      usernameInput.focus();
    } else {
      focusPasswordInput(passwordInput);
    }
    return;
  }

  const reasonCheck = resolveSignatureReason(reasonSelect, reasonCustom);
  if (!reasonCheck.valid) {
    displayModalOrToastError(errorBanner, reasonCheck.error);
    const customInput =
      typeof document !== "undefined"
        ? document.getElementById("sign-reason-custom") ||
          document.getElementById("sig-reason-custom")
        : null;
    if (
      requiresCustomSignatureReason(reasonSelect) &&
      typeof customInput?.focus === "function"
    ) {
      customInput.focus();
    }
    return;
  }

  const finalReason = requiresCustomSignatureReason(reasonSelect)
    ? reasonCheck.reason
    : `${reasonCheck.reason}${reasonCustom ? ": " + reasonCustom : ""}`;

  const cleanUsername = username;
  const cleanPassword = password;
  if (passwordInput) passwordInput.value = "";

  const expectedUserId = String(state.session.userId || "").trim();
  if (
    (isAuthenticatedSession() && !expectedUserId) ||
    (expectedUserId &&
      cleanUsername.toLowerCase() !== expectedUserId.toLowerCase())
  ) {
    displayModalOrToastError(
      errorBanner,
      "Signature Verification Rejected: Participant ID must match the signed-in participant account."
    );
    if (typeof usernameInput?.focus === "function") usernameInput.focus();
    return;
  }

  const handler =
    state.pendingSignableAction === "consent"
      ? handleConsentSignatureSubmission
      : handleEproSignatureSubmission;
  await handler({
    cleanUsername,
    cleanPassword,
    finalReason,
    errorBanner,
    passwordInput,
  });
}
