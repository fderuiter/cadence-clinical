// 21 CFR Part 11 electronic signature modal for ePRO and eConsent.
import {
  SEMANTIC_ACTIONS,
  decryptAESGCM,
  deriveKeyFromPIN,
  getFocusableElements,
  getTopActiveModalContainer,
  handoffFocus,
  hasActiveModalFocusTrap,
  requiresCustomSignatureReason,
  resolveSignatureReason,
  sha256,
  trapTabFocus,
} from "ui";
import { dispatchApi, isAuthenticatedSession } from "../api/client.js";
import {
  PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
  requestStepUpSignature,
} from "../api/signatureVerification.js";
import { state } from "../stores/state.js";
import {
  BEACON_CONSENT_SEMANTIC_ACTION,
  ensureLiveParticipantScope,
  formatLocalReceiptTimestamp,
  resolveConsentSiteKey,
  resolveConsentStudyKey,
  resolveConsentTenantKey,
} from "./consent-edge.js";
import {
  createNonExtractableCryptoKey,
  deleteDraft,
  getInMemorySessionKey,
  getWrappedMasterKeyConfig,
  queueSubmission,
  saveAssignmentsToDB,
  setInMemorySessionKey,
} from "../sync-queue.js";
import { demoNowIso, isDemoModeActive } from "../utils/demoMode.js";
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
  if (typeof document !== "undefined") {
    state.previouslyFocusedElement = document.activeElement;
  }
  document.getElementById("sign-username").value = state.session.userId || "";
  document.getElementById("sign-password").value = "";

  const reasonSelect = document.getElementById("sign-reason");
  const modalHeader = document.getElementById("portal-modal-title");
  const errorBanner = document.getElementById("modal-error-banner");
  if (errorBanner) {
    errorBanner.style.display = "none";
    errorBanner.setAttribute("role", "status");
    errorBanner.setAttribute("aria-live", "polite");
  }

  if (normalizedAction === "consent") {
    if (modalHeader)
      modalHeader.textContent = "eConsent Electronic Signature Required";
    reasonSelect.innerHTML = `
      <option value="Enrollment Confirmation and Consent">Enrollment Confirmation and Consent</option>
      <option value="Re-consent on amended protocol version">Re-consent on amended protocol version</option>
      <option value="Other">Other (specify below)</option>
    `;
    reasonSelect.value = "Enrollment Confirmation and Consent";
  } else {
    if (modalHeader) modalHeader.textContent = "Electronic Signature Required";
    reasonSelect.innerHTML = `
      <option value="Initial Questionnaire Completion">Initial Questionnaire Completion</option>
      <option value="Correction of previous entry">Correction of previous entry</option>
      <option value="Requested update by study coordinator">Requested update by study coordinator</option>
      <option value="Acknowledge important reminder">Acknowledge important reminder</option>
      <option value="Other">Other (specify below)</option>
    `;
    reasonSelect.value = "Initial Questionnaire Completion";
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
  // Credential hygiene: clear PIN / password from DOM immediately on cancel or Escape
  const passwordEl = document.getElementById("sign-password");
  if (passwordEl) passwordEl.value = "";
  const modalEl = document.getElementById("portal-sign-modal");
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
  if (errorBanner) {
    errorBanner.setAttribute("role", "alert");
    errorBanner.setAttribute("aria-live", "assertive");
    errorBanner.textContent = message;
    errorBanner.style.display = "block";
  } else {
    showToast(message, { variant: "error" });
  }
}

export async function verifyAndSubmitSignature() {
  const usernameInput = document.getElementById("sign-username");
  const passwordInput = document.getElementById("sign-password");
  const username = usernameInput.value.trim();
  const password = passwordInput.value;
  const reasonSelect = document.getElementById("sign-reason").value;
  const reasonCustom = document
    .getElementById("sign-reason-custom")
    .value.trim();
  const errorBanner = document.getElementById("modal-error-banner");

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
    if (
      !username &&
      usernameInput &&
      typeof usernameInput.focus === "function"
    ) {
      usernameInput.focus();
    } else if (passwordInput && typeof passwordInput.focus === "function") {
      passwordInput.focus();
    }
    return;
  }

  const reasonCheck = resolveSignatureReason(reasonSelect, reasonCustom);
  if (!reasonCheck.valid) {
    displayModalOrToastError(errorBanner, reasonCheck.error);
    const customInput = document.getElementById("sign-reason-custom");
    if (
      requiresCustomSignatureReason(reasonSelect) &&
      customInput &&
      typeof customInput.focus === "function"
    ) {
      customInput.focus();
    }
    return;
  }

  const finalReason = requiresCustomSignatureReason(reasonSelect)
    ? reasonCheck.reason
    : `${reasonCheck.reason}${reasonCustom ? ": " + reasonCustom : ""}`;

  // Preserve credentials into local variables and clear reactive DOM fields immediately before async call
  const cleanUsername = username;
  const cleanPassword = password;

  // Clear the actual DOM element for credential hygiene
  passwordInput.value = "";

  const actionType =
    state.pendingSignableAction === "consent" ? "consent" : "epro";

  // Enforce signer username match against active session identity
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
    if (usernameInput && typeof usernameInput.focus === "function") {
      usernameInput.focus();
    }
    return;
  }

  if (actionType === "consent") {
    // Re-check 15-minute biometric liveness freshness before any network submission
    if (isConsentLivenessExpired()) {
      expireConsentLiveness();
      displayModalOrToastError(
        errorBanner,
        `Signature Verification Rejected: ${LIVENESS_EXPIRED_MESSAGE}`
      );
      return;
    }

    // eConsent GxP/Part 11 Step-up signature flow on the participant edge
    const tpl = state.consentContent;
    const templateCode = tpl?.template_code || tpl?.template_id || "ICF-MAIN";
    const versionIndex = tpl?.version_index ?? 1;
    const consentRevision = tpl?.consent_revision || `v${versionIndex}.0`;
    let studyKey = resolveConsentStudyKey();
    let siteKey = resolveConsentSiteKey();
    let tenantKey = resolveConsentTenantKey();
    const locale =
      tpl?.locale || tpl?.language_code || state.consentLanguage || "en";

    if (isAuthenticatedSession()) {
      const scope = await ensureLiveParticipantScope(dispatchApi, {
        requireSite: true,
      });
      if (!scope.ok) {
        displayModalOrToastError(
          errorBanner,
          `Signature Verification Rejected: ${scope.message}`
        );
        return;
      }
      studyKey = scope.studyKey;
      siteKey = scope.siteKey;
      tenantKey = scope.tenantKey;
      const captureActionPath = `/api/v1/participant/studies/${encodeURIComponent(studyKey)}/consent`;

      const isDisallowedSyntheticLivenessToken = () =>
        !isDemoModeActive() &&
        typeof state.consentLivenessToken === "string" &&
        state.consentLivenessToken.trim().startsWith("mock_liveness_token_");

      if (!state.consentLivenessToken || isDisallowedSyntheticLivenessToken()) {
        expireConsentLiveness();
        displayModalOrToastError(
          errorBanner,
          `Signature Verification Rejected: ${LIVENESS_EXPIRED_MESSAGE}`
        );
        return;
      }

      try {
        // Step 1: obtain short-lived sig_token bound to exact participant-edge action & semantic_action
        const tokenResponse = await requestStepUpSignature(
          {
            username: cleanUsername,
            password: cleanPassword,
            action: captureActionPath,
            semanticAction: BEACON_CONSENT_SEMANTIC_ACTION,
          },
          { endpoint: PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT }
        );
        const sigToken = tokenResponse.sig_token;

        // Re-check liveness freshness immediately before posting to participant consent capture
        if (
          isConsentLivenessExpired() ||
          !state.consentLivenessToken ||
          isDisallowedSyntheticLivenessToken()
        ) {
          expireConsentLiveness();
          displayModalOrToastError(
            errorBanner,
            `Signature Verification Rejected: ${LIVENESS_EXPIRED_MESSAGE}`
          );
          return;
        }

        const subjectPseudonym = state.session.userId || cleanUsername;
        const digestSha256 =
          tpl?.document_digest_sha256 ||
          tpl?.digest_sha256 ||
          (await sha256(
            JSON.stringify(
              tpl || {
                template_code: templateCode,
                consent_revision: consentRevision,
              }
            )
          ));

        // Step 2: Capture signed consent document on the isolated participant edge
        const signResponse = await dispatchApi(
          captureActionPath.replace(/^\/+/, ""),
          {
            method: "POST",
            body: JSON.stringify({
              tenant_key: tenantKey,
              study_key: studyKey,
              site_key: siteKey,
              participant_key: subjectPseudonym,
              template_code: templateCode,
              consent_revision: consentRevision,
              locale,
              comprehension_attestation_token:
                state.consentComprehensionToken || "",
              liveness_attestation_token: state.consentLivenessToken,
              signing_intent: finalReason,
              document_digest_sha256: digestSha256,
            }),
            headers: {
              "X-Sig-Token": sigToken,
            },
          }
        );

        if (
          !signResponse ||
          typeof signResponse !== "object" ||
          signResponse.error ||
          signResponse.persisted === false ||
          signResponse.succeeded === false
        ) {
          throw new Error(
            "Electronic consent persistence service is unavailable. Nothing was saved."
          );
        }

        const confirmation = signResponse.confirmation || signResponse;
        const receiptTs = formatLocalReceiptTimestamp(
          confirmation?.signed_at_utc ||
            confirmation?.signedAtUtc ||
            demoNowIso()
        );
        state.consentSignedReceipt = {
          templateTitle: tpl?.template_name || "Main Informed Consent Form",
          revision:
            confirmation?.consent_revision ||
            confirmation?.consentRevision ||
            consentRevision,
          locale: confirmation?.locale || locale,
          signedAtLocal: receiptTs.formatted,
          timeZone: receiptTs.timeZone,
          signatureReceiptId:
            confirmation?.signature_receipt_id ||
            confirmation?.signatureReceiptId ||
            null,
          auditBlockHash:
            confirmation?.audit_block_hash ||
            confirmation?.auditBlockHash ||
            null,
        };

        // Set local signed state ONLY after verified server persistence
        state.consentSigned = true;

        // Write audit ledger record
        await logAuditRecord(
          "SIGN_CONSENT",
          {
            template_id: templateCode,
            version_index: versionIndex,
            consent_revision: consentRevision,
            subject_pseudonym: subjectPseudonym,
          },
          `Informed Consent Signed and Verified: "${cleanUsername}" with declaration: "${finalReason}"`
        );

        state.initiatingButton = null;
        state.previouslyFocusedElement = null;
        closeSignatureModal();
        showToast("Informed Consent successfully signed and archived!");
        await loadConsentDetails();
      } catch (err) {
        // Show in accessible error status banner, focus #sign-password for retry, and preserve credential hygiene
        displayModalOrToastError(
          errorBanner,
          `Signature Verification Rejected: ${err.message}`
        );
        if (passwordInput && typeof passwordInput.focus === "function") {
          passwordInput.focus();
        }
      }
    } else if (allowUnbackedAction("Electronic consent signature")) {
      // Explicit demo mode only
      const receiptTs = formatLocalReceiptTimestamp(demoNowIso());
      state.consentSignedReceipt = {
        templateTitle: tpl?.template_name || "Main Informed Consent Form",
        revision: consentRevision,
        locale,
        signedAtLocal: receiptTs.formatted,
        timeZone: receiptTs.timeZone,
        signatureReceiptId: null,
        auditBlockHash: null,
      };
      state.consentSigned = true;

      await logAuditRecord(
        "SIGN_CONSENT",
        {
          template_id: templateCode,
          version_index: versionIndex,
          consent_revision: consentRevision,
          subject_pseudonym: state.session.userId,
        },
        `Informed Consent Signed and Verified (Demo Mode): "${cleanUsername}" with declaration: "${finalReason}"`
      );

      state.initiatingButton = null;
      state.previouslyFocusedElement = null;
      closeSignatureModal();
      showToast(
        "Informed Consent signed in Demo Mode (synthetic preview only)."
      );
      await loadConsentDetails();
    } else {
      const refusalMsg =
        "Electronic consent cannot be signed while unauthenticated or when signature verification services are unavailable. Nothing was saved.";
      displayModalOrToastError(errorBanner, refusalMsg);
      if (passwordInput && typeof passwordInput.focus === "function") {
        passwordInput.focus();
      }
    }
  } else {
    // Default ePRO questionnaire submission
    if (state.pendingReconsent) {
      displayModalOrToastError(errorBanner, RECONSENT_EPRO_GATE_MESSAGE);
      return;
    }

    // Verify online OIDC Account Password or offline local Security PIN before accepting signature
    if (isAuthenticatedSession() && checkOnline()) {
      try {
        const eproActionPath = "/api/v1/interop/epro/submit";
        await requestStepUpSignature({
          username: cleanUsername,
          password: cleanPassword,
          action: eproActionPath,
          semanticAction: SEMANTIC_ACTIONS.COLLECTION_SIGN,
        });
      } catch (err) {
        displayModalOrToastError(
          errorBanner,
          `Signature Verification Rejected: ${err.message}`
        );
        if (passwordInput && typeof passwordInput.focus === "function") {
          passwordInput.focus();
        }
        return;
      }
    } else {
      const wrappedConfig = await getWrappedMasterKeyConfig(
        state.session.userId
      );
      if (wrappedConfig && wrappedConfig.wrappedKey && wrappedConfig.salt) {
        if (!/^\d+$/.test(cleanPassword)) {
          displayModalOrToastError(
            errorBanner,
            "Signature Verification Rejected: Please enter your numeric Security PIN."
          );
          if (passwordInput && typeof passwordInput.focus === "function") {
            passwordInput.focus();
          }
          return;
        }
        try {
          const kwk = await deriveKeyFromPIN(cleanPassword, wrappedConfig.salt);
          let decrypted;
          try {
            decrypted = await decryptAESGCM(wrappedConfig.wrappedKey, kwk);
          } finally {
            if (kwk instanceof Uint8Array) {
              kwk.fill(0);
            }
          }
          if (!getInMemorySessionKey() && decrypted?.masterKey) {
            const rawMasterKey = new Uint8Array(decrypted.masterKey);
            if (Array.isArray(decrypted.masterKey)) {
              decrypted.masterKey.fill(0);
            }
            const cryptoKey = await createNonExtractableCryptoKey(rawMasterKey);
            if (
              rawMasterKey instanceof Uint8Array &&
              cryptoKey !== rawMasterKey
            ) {
              rawMasterKey.fill(0);
            }
            setInMemorySessionKey(cryptoKey);
          } else if (Array.isArray(decrypted?.masterKey)) {
            decrypted.masterKey.fill(0);
          }
        } catch {
          displayModalOrToastError(
            errorBanner,
            "Signature Verification Rejected: Incorrect Security PIN."
          );
          if (passwordInput && typeof passwordInput.focus === "function") {
            passwordInput.focus();
          }
          return;
        }
      } else if (!allowUnbackedAction("Offline ePRO diary signature")) {
        displayModalOrToastError(
          errorBanner,
          "Signature Verification Rejected: Security PIN is not configured on this device. Please sign in online or configure your Security PIN."
        );
        if (passwordInput && typeof passwordInput.focus === "function") {
          passwordInput.focus();
        }
        return;
      }
    }

    closeSignatureModal();

    const active = state.activeQuestionnaire;
    if (!active?.assignment || !active?.instrument) {
      showToast(
        "This survey is no longer active. Returning you to My Surveys.",
        { variant: "error" }
      );
      showView("view-tasks");
      return;
    }

    const rawAnswers = JSON.parse(JSON.stringify(active.answers));

    // Queue submission locally inside IndexedDB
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
      const formErr = document.getElementById("questionnaire-form-error");
      const queueErrMsg =
        "Could not queue submission locally. Please try again.";
      if (formErr) {
        formErr.textContent = queueErrMsg;
        formErr.style.display = "block";
      }
      showToast(queueErrMsg, { variant: "error" });
      return;
    }

    try {
      await deleteDraft(active.assignment.id);
    } catch (err) {
      console.warn("Could not delete draft on submission:", err);
    }

    // Perform GxP audit logging locally
    await logAuditRecord(
      "EPRO_SUBMIT",
      {
        diary_id: active.instrument.id,
        answers: rawAnswers,
        assignment_id: active.assignment.id,
        sequence_number: queuedItem.sequence_number,
      },
      `Verified Electronic Signature: "${cleanUsername}" with statement "${finalReason}"`
    );

    // Keep assignment in PENDING_SYNC until server sync confirms persistence
    if (state.draftPresence && state.draftPresence[active.assignment.id]) {
      const nextPresence = { ...state.draftPresence };
      delete nextPresence[active.assignment.id];
      state.draftPresence = nextPresence;
    }
    const foundAssign = state.assignments.find(
      (a) => a.id === active.assignment.id
    );
    if (foundAssign) {
      foundAssign.status = "PENDING_SYNC";
      foundAssign.has_draft = false;
      foundAssign.queued_at = queuedItem.device_timestamp;
      try {
        await saveAssignmentsToDB(state.assignments);
      } catch (dbErr) {
        console.warn("Could not persist pending assignment status:", dbErr);
      }
    }

    state.activeQuestionnaire = null;
    showToast(
      "Diary signed and queued locally — pending server confirmation before completion."
    );

    // Recalculate and update views
    renderTasks();
    renderCompliance();
    showView("view-tasks");

    // Attempt sync immediately (promotes to COMPLETED only when server confirms)
    await syncOfflineQueue(false, {
      autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
    });
  }
}
