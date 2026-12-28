// 21 CFR Part 11 electronic signature modal for ePRO and eConsent.
import {
  getFocusableElements,
  getTopActiveModalContainer,
  handoffFocus,
  hasActiveModalFocusTrap,
  trapTabFocus,
} from "ui/composables";
import { dispatchApi, isAuthenticatedSession } from "../api/client.js";
import {
  PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
  requestStepUpSignature,
} from "../api/signatureVerification.js";
import { state } from "../stores/state.js";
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
  if (state.signatureBusy) return;
  const modal =
    typeof document !== "undefined"
      ? document.getElementById("portal-sign-modal")
      : null;
  if (!modal || isManagedByClinicalModal(modal)) return;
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

let latestSubmission = 0;

export async function verifyAndSubmitSignature(submittedPayload) {
  // Before the first await: a form that locks later drops what is typed until then,
  // and the last attempt's error would still look like the answer to this one.
  const submission = ++latestSubmission;
  state.signatureBusy = true;
  state.modalError = "";
  try {
    return await submitSignature(submittedPayload);
  } finally {
    if (submission === latestSubmission) state.signatureBusy = false;
  }
}

async function submitSignature(submittedPayload) {
  const { executeSignatureSubmission } = await import("./signature-submit.js");
  return executeSignatureSubmission(submittedPayload, {
    checkOnline,
    closeSignatureModal,
    dispatchApi,
    endpoint: PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
    expireConsentLiveness,
    isAuthenticatedSession,
    isConsentLivenessExpired,
    livenessExpiredMessage: LIVENESS_EXPIRED_MESSAGE,
    loadConsentDetails,
    logAuditRecord,
    reconsentEproGateMessage: RECONSENT_EPRO_GATE_MESSAGE,
    renderCompliance,
    renderTasks,
    requestStepUpSignature,
    showView,
    syncOfflineQueue,
  });
}
