// Event bindings for the controls the feature modules own. Tab ARIA and
// keyboard navigation live declaratively in TabBar.vue + router/routes.js.
import { isAuthenticatedSession } from "../api/client.js";
import { retryCompliance } from "../features/compliance.js";
import {
  claimCoordinatorLivenessFallback,
  ensureConsentLivenessFresh,
  isConsentLivenessExpired,
  loadConsentDetails,
  renderConsentUI,
  submitConsentAnswers,
  verifyBiometricLiveness,
} from "../features/consent.js";
import { state } from "../stores/state.js";
import { retryInbox } from "../features/inbox.js";
import {
  requestCancelQuestionnaire,
  requestQuestionnaireSignature,
  saveAndLeaveQuestionnaire,
} from "../features/questionnaire.js";
import {
  closeSignatureModal,
  openSignatureModal,
  verifyAndSubmitSignature,
} from "../features/signature.js";
import { syncOfflineQueue } from "../features/sync.js";
import { retryTasks } from "../features/tasks.js";
import { isDemoModeActive } from "../utils/demoMode.js";

export function bindPortalControls() {
  // Attach "Sync Now" button listener
  const btnSyncNow = document.getElementById("btn-sync-now");
  if (btnSyncNow) {
    btnSyncNow.addEventListener("click", () => {
      syncOfflineQueue(true, {
        autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
      });
    });
  }

  const btnBack = document.getElementById("btn-back-to-tasks");
  if (btnBack && btnBack.dataset.vueBound !== "true") {
    btnBack.addEventListener("click", saveAndLeaveQuestionnaire);
  }

  const btnCancel = document.getElementById("btn-cancel-questionnaire");
  if (btnCancel && btnCancel.dataset.vueBound !== "true") {
    btnCancel.addEventListener("click", requestCancelQuestionnaire);
  }

  const btnSubmit = document.getElementById("btn-submit-questionnaire");
  if (btnSubmit)
    btnSubmit.addEventListener("click", requestQuestionnaireSignature);

  // Modal actions
  const btnModalCancel = document.getElementById("btn-modal-cancel");
  if (btnModalCancel)
    btnModalCancel.addEventListener("click", closeSignatureModal);

  const btnModalSign = document.getElementById("btn-modal-sign");
  if (btnModalSign)
    btnModalSign.addEventListener("click", verifyAndSubmitSignature);

  // eConsent visual element binding (supports both initial mount and lazy ConsentView mount)
  const bindConsentControl = (id, eventName, handler) => {
    const el = document.getElementById(id);
    if (el && !el.dataset.consentBound) {
      el.dataset.consentBound = "true";
      el.addEventListener(eventName, handler);
    }
  };

  const bindConsentControls = () => {
    bindConsentControl("consent-lang-selector", "change", () => {
      void loadConsentDetails();
    });

    bindConsentControl("btn-retry-consent", "click", () => {
      void loadConsentDetails();
    });

    bindConsentControl("btn-submit-consent-answers", "click", () => {
      void submitConsentAnswers();
    });

    bindConsentControl("btn-verify-liveness", "click", () => {
      void verifyBiometricLiveness();
    });

    bindConsentControl("btn-claim-coordinator-liveness", "click", () => {
      void claimCoordinatorLivenessFallback();
    });

    bindConsentControl("btn-trigger-consent-sign", "click", () => {
      if (isConsentLivenessExpired()) {
        ensureConsentLivenessFresh();
        return;
      }
      openSignatureModal("consent");
    });

    if (
      state.consentContent &&
      document.getElementById("consent-template-title")
    ) {
      renderConsentUI();
    }
  };

  bindConsentControls();
  if (typeof window !== "undefined" && !window.__cadenceConsentMountListener) {
    window.__cadenceConsentMountListener = true;
    window.addEventListener(
      "cadence:consent-view-mounted",
      bindConsentControls
    );
  }

  // Retry Handlers
  const btnRetryTasks = document.getElementById("btn-retry-tasks");
  if (btnRetryTasks) {
    btnRetryTasks.addEventListener("click", retryTasks);
  }

  const btnRetryInbox = document.getElementById("btn-retry-inbox");
  if (btnRetryInbox) {
    btnRetryInbox.addEventListener("click", retryInbox);
  }

  const btnRetryCompliance = document.getElementById("btn-retry-compliance");
  if (btnRetryCompliance) {
    btnRetryCompliance.addEventListener("click", retryCompliance);
  }
}
