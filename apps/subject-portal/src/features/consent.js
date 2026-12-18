// 5. My Consent: approved content, comprehension check and consent signing.
import { watch } from "vue";
import { DEMO_CAMERA_CHECK_PNG_FRAMES } from "demo-fixtures";
import { handoffFocus } from "ui/composables";
import {
  interpretComprehensionResult,
  normalizeApprovedConsent,
  shapeComprehensionAnswers,
} from "ui/econsent";
import { validateField } from "ui/signing";

import { dispatchApi, isAuthenticatedSession } from "../api/client.js";
import { state } from "../stores/state.js";
import { isDemoBuild, isDemoModeActive } from "../utils/demoMode.js";
import {
  formatConsentEditionLabel,
  formatConsentLanguageLabel,
  resolveFriendlyStudyTitle,
} from "../utils/participantCopy.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import {
  bindDelegatedClinicalWidgets,
  createClinicalRadioGrid,
} from "../widgets/clinical-fields.js";
import {
  clearFieldInvalid,
  markFieldInvalid,
} from "../widgets/field-errors.js";
import { showToast } from "../widgets/toast.js";
import {
  buildLocalizedDemoConsent,
  ensureLiveParticipantScope,
  hydrateParticipantContextFromEdge,
  normalizeParticipantTemplateResponse,
  resolveConsentStudyKey,
  setConsentActiveStep,
} from "./consent-edge.js";

// 5. My Consent (eConsent ICF Review, Comprehension, and Signature)

export const LIVENESS_EXPIRED_MESSAGE =
  "Identity check expired after 15 minutes. Please verify your identity again with the camera check or study coordinator before signing.";

let livenessExpiryTimer = null;
let livenessWatcherStop = null;

function clearLivenessExpiryTimer() {
  if (livenessExpiryTimer) {
    clearTimeout(livenessExpiryTimer);
    livenessExpiryTimer = null;
  }
}

export function isConsentLivenessExpired(nowMs = Date.now()) {
  if (!state.consentLivenessExpiresAt) {
    return false;
  }
  const parsedMs = Date.parse(state.consentLivenessExpiresAt);
  if (Number.isNaN(parsedMs)) {
    return true;
  }
  return parsedMs <= nowMs;
}

export function expireConsentLiveness(message = LIVENESS_EXPIRED_MESSAGE) {
  clearLivenessExpiryTimer();
  state.livenessVerified = false;
  state.consentLivenessToken = null;

  if (typeof document !== "undefined") {
    const banner = document.getElementById("liveness-status-banner");
    if (banner) {
      banner.setAttribute("role", "alert");
      banner.setAttribute("aria-live", "assertive");
      banner.textContent = message;
      banner.style.display = "block";
      banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
      banner.style.color = "var(--semantic-color-error-text-dark)";
      banner.style.border = "1px solid var(--semantic-color-error)";
    }
    const btnSign = document.getElementById("btn-trigger-consent-sign");
    if (btnSign) {
      btnSign.disabled = true;
    }
    updateConsentReadinessGuidance();
  }
}

export function ensureConsentLivenessFresh(nowMs = Date.now()) {
  if (isConsentLivenessExpired(nowMs)) {
    expireConsentLiveness();
    return false;
  }
  return Boolean(state.livenessVerified && state.consentLivenessToken);
}

function scheduleLivenessExpiryCheck(expiresAtIso) {
  clearLivenessExpiryTimer();
  if (!expiresAtIso) return;
  const expiresMs = Date.parse(expiresAtIso);
  if (Number.isNaN(expiresMs)) {
    expireConsentLiveness();
    return;
  }
  const delayMs = expiresMs - Date.now();
  if (delayMs <= 0) {
    expireConsentLiveness();
    return;
  }
  livenessExpiryTimer = setTimeout(() => {
    livenessExpiryTimer = null;
    if (isConsentLivenessExpired()) {
      expireConsentLiveness();
    }
  }, delayMs);
  if (livenessExpiryTimer && typeof livenessExpiryTimer.unref === "function") {
    livenessExpiryTimer.unref();
  }
}

function ensureLivenessExpiryWatcher() {
  if (livenessWatcherStop) return;
  livenessWatcherStop = watch(
    () => state.consentLivenessExpiresAt,
    (nextExpiresAt) => {
      if (!nextExpiresAt) {
        clearLivenessExpiryTimer();
        return;
      }
      if (isConsentLivenessExpired()) {
        expireConsentLiveness();
      } else {
        scheduleLivenessExpiryCheck(nextExpiresAt);
      }
    }
  );
}

export async function loadConsentDetails() {
  const loadingEl = document.getElementById("consent-loading");
  const failureEl = document.getElementById("consent-failure");
  const contentEl = document.getElementById("consent-content-wrapper");
  const errorMsgEl = document.getElementById("consent-error-msg");
  const langSelector = document.getElementById("consent-lang-selector");
  const startedInFailure =
    typeof document !== "undefined" &&
    Boolean(failureEl && failureEl.contains(document.activeElement));

  if (loadingEl) loadingEl.style.display = "block";
  if (failureEl) failureEl.style.display = "none";
  if (contentEl) contentEl.style.display = "none";

  const previousLanguage = state.consentLanguage;
  if (langSelector && langSelector.value) {
    state.consentLanguage = langSelector.value;
  } else if (!state.consentLanguage) {
    state.consentLanguage = "en";
  }

  try {
    if (isAuthenticatedSession()) {
      let studyKey = resolveConsentStudyKey();
      if (!studyKey) {
        await hydrateParticipantContextFromEdge(dispatchApi);
        studyKey = resolveConsentStudyKey();
      }
      if (!studyKey) {
        throw new Error(
          "Your verified study assignment is missing a canonical study identifier. Please sign out and sign in again, or contact your study coordinator."
        );
      }
      const rawTemplate = await dispatchApi(
        `api/v1/participant/studies/${encodeURIComponent(studyKey)}/consent/template?locale=${encodeURIComponent(state.consentLanguage)}`
      );
      const normalized = normalizeParticipantTemplateResponse(
        rawTemplate,
        studyKey,
        state.consentLanguage
      );
      state.consentContent = normalized.consentContent;
      state.consentCheck = normalized.consentCheck;
      state.consentSupportedLocales = normalized.supportedLocales;
    } else if (
      (isDemoBuild() || import.meta.env.MODE === "test") &&
      isDemoModeActive()
    ) {
      const demoConsent = buildLocalizedDemoConsent(state.consentLanguage);
      state.consentContent = demoConsent.consentContent;
      state.consentCheck = demoConsent.consentCheck;
      state.consentSupportedLocales = demoConsent.supportedLocales;
    } else {
      state.consentContent = null;
      state.consentCheck = null;
      throw new Error(
        "Please sign in with an active study connection to access your electronic consent documents."
      );
    }

    if (previousLanguage && previousLanguage !== state.consentLanguage) {
      state.consentLanguageAnnouncement = `Consent document updated to ${formatConsentLanguageLabel(state.consentLanguage)}.`;
    }

    renderConsentUI();
    if (startedInFailure) {
      if (state.consentSigned) {
        void handoffFocus([
          "#consent-signed-heading",
          "#consent-view-heading",
          "#main-content",
        ]);
      } else {
        void handoffFocus([
          () =>
            contentEl?.querySelector(
              "input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled]), a[href]"
            ) || null,
          "#consent-view-heading",
          "#main-content",
        ]);
      }
    }
  } catch (err) {
    if (loadingEl) loadingEl.style.display = "none";
    if (failureEl) {
      failureEl.style.display = "block";
      if (errorMsgEl) errorMsgEl.textContent = err.message || err;
    }
    if (startedInFailure) {
      void handoffFocus([
        "#btn-retry-consent",
        "#consent-view-heading",
        "#main-content",
      ]);
    }
  }
}

export function renderConsentUI() {
  const loadingEl = document.getElementById("consent-loading");
  const contentEl = document.getElementById("consent-content-wrapper");
  const statusBadge = document.getElementById("consent-status-badge");

  if (loadingEl) loadingEl.style.display = "none";
  if (contentEl) contentEl.style.display = "block";

  const tpl = state.consentContent;
  const check = state.consentCheck;

  if (!tpl) return;

  // Render Status Badge
  if (statusBadge) {
    if (state.consentSigned) {
      statusBadge.textContent = "Signed & Archived";
      statusBadge.className = "status-pill completed";
    } else if (state.consentPassed) {
      statusBadge.textContent = "Check Passed";
      statusBadge.className = "status-pill pending";
    } else {
      statusBadge.textContent = "Pending Check";
      statusBadge.className = "status-pill overdue";
    }
  }

  // 1. Render Metadata and Clauses (Informed Consent document)
  document.getElementById("consent-template-title").textContent =
    tpl.template_name;

  const metaDisplay = document.getElementById("consent-metadata-display");
  const friendlyStudy = resolveFriendlyStudyTitle(
    tpl.study_id || state.session?.studyId
  );
  const friendlyEdition = formatConsentEditionLabel(
    tpl.document_version ?? tpl.protocol_version ?? tpl.version_index
  );
  const friendlyLanguage = formatConsentLanguageLabel(tpl.language_code);
  metaDisplay.innerHTML = `
    <span><strong>Study:</strong> ${friendlyStudy}</span> |
    <span><strong>Document Version:</strong> ${friendlyEdition}</span> |
    <span><strong>Language:</strong> ${friendlyLanguage}</span>
  `;

  // Parse and order display sections using ui normalizer
  const sections = normalizeApprovedConsent(tpl);
  const clausesContainer = document.getElementById("consent-clauses-container");
  clausesContainer.innerHTML = "";

  const clauseSections = sections.filter((s) => s.type === "clause");
  clausesContainer.innerHTML = clauseSections
    .map(
      (sec) => `
    <article class="consent-clause-item">
      <h3 class="consent-clause-title">${sec.title}</h3>
      <p class="consent-clause-body">${sec.content}</p>
    </article>
  `
    )
    .join("");

  // 2. Render Comprehension checks (Step 1)
  const qContainer = document.getElementById("consent-questions-container");
  qContainer.innerHTML = "";

  const signedCard = document.getElementById("consent-signed-card");

  if (state.consentSigned) {
    const compCard = document.getElementById("consent-comprehension-card");
    const livenessCard = document.getElementById("consent-liveness-card");
    const signCard = document.getElementById("consent-signature-card");
    const activeInsideHiddenStep =
      typeof document !== "undefined" &&
      Boolean(
        compCard?.contains(document.activeElement) ||
        livenessCard?.contains(document.activeElement) ||
        signCard?.contains(document.activeElement) ||
        document.activeElement === document.body
      );
    if (compCard) compCard.style.display = "none";
    if (livenessCard) livenessCard.style.display = "none";
    if (signCard) signCard.style.display = "none";
    if (signedCard) signedCard.style.display = "block";
    if (activeInsideHiddenStep && state.currentView === "view-consent") {
      void handoffFocus([
        "#consent-signed-heading",
        "#consent-view-heading",
        "#main-content",
      ]);
    }
    return;
  } else {
    if (signedCard) signedCard.style.display = "none";
    document.getElementById("consent-comprehension-card").style.display =
      "block";
    const livenessCard = document.getElementById("consent-liveness-card");
    if (livenessCard) livenessCard.style.display = "block";
    document.getElementById("consent-signature-card").style.display = "block";
  }

  if (check && check.questions && check.questions.length > 0) {
    let formHtml = `<div class="clinical-form-grid" style="gap: 16px;">`;
    check.questions.forEach((q) => {
      formHtml += createClinicalRadioGrid(
        q.id,
        q.text,
        q.options || ["Yes", "No"],
        "",
        null,
        12
      );
    });
    formHtml += `</div>`;
    qContainer.innerHTML = formHtml;
    bindDelegatedClinicalWidgets(qContainer);
  } else {
    qContainer.innerHTML = `<div class="loading-state">No comprehension questions configured for this template.</div>`;
  }

  // Update signing button state - requires BOTH comprehension check pass AND non-expired liveness verification
  ensureLivenessExpiryWatcher();
  if (isConsentLivenessExpired()) {
    expireConsentLiveness();
  }
  const btnSign = document.getElementById("btn-trigger-consent-sign");
  if (btnSign) {
    btnSign.disabled = !(
      state.consentPassed &&
      state.livenessVerified &&
      !isConsentLivenessExpired()
    );
  }
  updateConsentReadinessGuidance();
}

export function updateConsentReadinessGuidance() {
  const hintEl = document.getElementById("consent-sign-readiness-hint");
  if (!hintEl) return;

  if (state.consentSigned) {
    hintEl.textContent = "Your signed consent form is saved.";
    return;
  }

  if (state.consentPassed && state.livenessVerified) {
    hintEl.textContent =
      "All checks are complete. You can now sign your consent form.";
    return;
  }

  if (!state.consentPassed && !state.livenessVerified) {
    hintEl.innerHTML = `Before you can sign, please finish both quick checks: <a href="#consent-comprehension-card" id="link-jump-comprehension" class="consent-step-link">Step 2: Quick Understanding Check</a> and <a href="#consent-liveness-card" id="link-jump-liveness" class="consent-step-link">Step 3: Quick Camera Check</a>.`;
  } else if (!state.consentPassed) {
    hintEl.innerHTML = `Almost ready to sign! Please finish <a href="#consent-comprehension-card" id="link-jump-comprehension" class="consent-step-link">Step 2: Quick Understanding Check</a>.`;
  } else {
    hintEl.innerHTML = `Almost ready to sign! Please finish <a href="#consent-liveness-card" id="link-jump-liveness" class="consent-step-link">Step 3: Quick Camera Check</a>.`;
  }

  const bindStepJump = (linkId, targetId, stepNumber) => {
    const linkEl = document.getElementById(linkId);
    if (!linkEl) return;
    linkEl.addEventListener("click", (event) => {
      event.preventDefault();
      setConsentActiveStep(stepNumber, { focus: false });
      void handoffFocus(() => document.getElementById(targetId), {
        scrollIfOffscreen: true,
      });
    });
  };

  bindStepJump("link-jump-comprehension", "consent-comprehension-card", 2);
  bindStepJump("link-jump-liveness", "consent-liveness-card", 3);
}

const COORDINATOR_FALLBACK_GUIDANCE =
  "Coordinator identity checks can only be started by your study coordinator during a clinic or video visit.";

const LIVE_SESSION_REQUIRED_GUIDANCE =
  "Live camera verification requires an active signed-in session. Signing remains locked until your identity is verified — please sign in online or ask your study coordinator to complete an in-person or video check with you.";

const LIVE_CAMERA_UNAVAILABLE_GUIDANCE =
  "Live camera verification is unavailable on this device or camera access was not granted. Signing remains locked until your identity is verified — please allow camera access and try again, or ask your study coordinator to complete an in-person or video check with you.";

export const LIVE_VERIFIER_UNAVAILABLE_GUIDANCE =
  "Live camera identity verification is currently unavailable. Signing remains locked until your identity is verified — please contact your study coordinator to complete an authorized in-person or video identity check.";

const LIVE_VERIFICATION_FAILED_GUIDANCE =
  "We could not verify your camera check. Signing remains locked until your identity is verified — please try again or ask your study coordinator to complete an in-person or video check with you.";

function setLivenessBlockedState(banner, message) {
  state.livenessVerified = false;
  state.consentLivenessToken = null;
  state.consentLivenessExpiresAt = null;
  if (banner) {
    banner.setAttribute("role", "alert");
    banner.setAttribute("aria-live", "assertive");
    banner.textContent = message;
    banner.style.display = "block";
    banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
    banner.style.color = "var(--semantic-color-error-text-dark)";
    banner.style.border = "1px solid var(--semantic-color-error)";
  }
  const btnSign =
    typeof document !== "undefined"
      ? document.getElementById("btn-trigger-consent-sign")
      : null;
  if (btnSign) {
    btnSign.disabled = true;
  }
  renderConsentUI();
}

function isValidPngBase64Frame(frameBase64) {
  if (
    typeof frameBase64 !== "string" ||
    frameBase64.length < 32 ||
    frameBase64.length > 3 * 1024 * 1024
  ) {
    return false;
  }
  try {
    const binary = atob(frameBase64);
    if (binary.length < 24) {
      return false;
    }
    const pngSignature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
    for (let i = 0; i < pngSignature.length; i += 1) {
      if (binary.charCodeAt(i) !== pngSignature[i]) {
        return false;
      }
    }
    if (binary.slice(12, 16) !== "IHDR") {
      return false;
    }
    const width =
      ((binary.charCodeAt(16) << 24) |
        (binary.charCodeAt(17) << 16) |
        (binary.charCodeAt(18) << 8) |
        binary.charCodeAt(19)) >>>
      0;
    const height =
      ((binary.charCodeAt(20) << 24) |
        (binary.charCodeAt(21) << 16) |
        (binary.charCodeAt(22) << 8) |
        binary.charCodeAt(23)) >>>
      0;
    return width > 0 && height > 0;
  } catch {
    return false;
  }
}

async function captureConsentedCameraFrames() {
  const getUserMedia = globalThis.navigator?.mediaDevices?.getUserMedia;
  if (typeof getUserMedia !== "function" || typeof document === "undefined") {
    return null;
  }

  let stream = null;
  let videoEl = null;
  let canvasEl = null;
  try {
    stream = await getUserMedia.call(globalThis.navigator.mediaDevices, {
      video: {
        facingMode: "user",
        width: { ideal: 320 },
        height: { ideal: 240 },
      },
      audio: false,
    });
    const videoTracks =
      typeof stream?.getVideoTracks === "function"
        ? stream.getVideoTracks()
        : typeof stream?.getTracks === "function"
          ? stream.getTracks()
          : [];
    if (!stream || videoTracks.length === 0) {
      return null;
    }

    videoEl = document.createElement("video");
    videoEl.muted = true;
    videoEl.playsInline = true;
    if ("srcObject" in videoEl) {
      videoEl.srcObject = stream;
    }
    if (typeof videoEl.play === "function") {
      try {
        await videoEl.play();
      } catch {
        // Proceed if media frame dimensions/context are still readable
      }
    }

    const width = Math.max(1, Number(videoEl.videoWidth) || 320);
    const height = Math.max(1, Number(videoEl.videoHeight) || 240);
    canvasEl = document.createElement("canvas");
    canvasEl.width = width;
    canvasEl.height = height;
    const ctx =
      typeof canvasEl.getContext === "function"
        ? canvasEl.getContext("2d")
        : null;
    if (!ctx || typeof ctx.drawImage !== "function") {
      return null;
    }

    const demoFrameSet = new Set(
      Array.isArray(DEMO_CAMERA_CHECK_PNG_FRAMES)
        ? DEMO_CAMERA_CHECK_PNG_FRAMES
        : []
    );
    const capturedFrames = [];
    for (let i = 0; i < 2; i += 1) {
      ctx.drawImage(videoEl, 0, 0, width, height);
      const dataUrl =
        typeof canvasEl.toDataURL === "function"
          ? canvasEl.toDataURL("image/png")
          : "";
      if (
        typeof dataUrl !== "string" ||
        !dataUrl.startsWith("data:image/png;base64,")
      ) {
        return null;
      }
      const base64Frame = dataUrl.slice("data:image/png;base64,".length).trim();
      if (
        !isValidPngBase64Frame(base64Frame) ||
        demoFrameSet.has(base64Frame)
      ) {
        return null;
      }
      capturedFrames.push(base64Frame);
    }

    return capturedFrames;
  } catch {
    return null;
  } finally {
    if (canvasEl) {
      canvasEl.width = 0;
      canvasEl.height = 0;
    }
    if (videoEl) {
      try {
        videoEl.pause?.();
      } catch {
        // Ignore pause cleanup errors
      }
      if ("srcObject" in videoEl) {
        videoEl.srcObject = null;
      }
    }
    if (stream && typeof stream.getTracks === "function") {
      for (const track of stream.getTracks()) {
        try {
          track.stop?.();
        } catch {
          // Ignore track stop errors
        }
      }
    }
  }
}

export async function verifyBiometricLiveness(isFallback = false) {
  ensureLivenessExpiryWatcher();
  clearLivenessExpiryTimer();
  const banner = document.getElementById("liveness-status-banner");
  if (banner) banner.style.display = "none";

  if (isFallback) {
    setLivenessBlockedState(banner, COORDINATOR_FALLBACK_GUIDANCE);
    return;
  }

  const demoMode =
    (isDemoBuild() || import.meta.env.MODE === "test") && isDemoModeActive();

  try {
    let response;
    let framesToSubmit = null;
    if (demoMode) {
      const demoFrames = Array.isArray(DEMO_CAMERA_CHECK_PNG_FRAMES)
        ? [...DEMO_CAMERA_CHECK_PNG_FRAMES]
        : [];
      if (demoFrames.length === 0) {
        setLivenessBlockedState(banner, LIVE_CAMERA_UNAVAILABLE_GUIDANCE);
        return;
      }

      if (isAuthenticatedSession()) {
        framesToSubmit = demoFrames;
      } else if (allowUnbackedAction("Biometric liveness verification")) {
        const token = `mock_liveness_token_${state.session.userId}_camera_${Date.now()}`;
        response = {
          liveness_token: token,
          is_live: true,
          anti_spoof_score: 0.98,
          expires_at: new Date(Date.now() + 15 * 60 * 1000).toISOString(),
          status: "VERIFIED",
        };
      } else {
        setLivenessBlockedState(banner, LIVE_SESSION_REQUIRED_GUIDANCE);
        return;
      }
    } else {
      if (!isAuthenticatedSession()) {
        setLivenessBlockedState(banner, LIVE_SESSION_REQUIRED_GUIDANCE);
        return;
      }

      const liveFrames = await captureConsentedCameraFrames();
      if (!liveFrames || liveFrames.length === 0) {
        setLivenessBlockedState(banner, LIVE_CAMERA_UNAVAILABLE_GUIDANCE);
        return;
      }
      framesToSubmit = liveFrames;
    }

    if (framesToSubmit) {
      const scope = await ensureLiveParticipantScope(dispatchApi, {
        requireSite: true,
      });
      if (!scope.ok) {
        setLivenessBlockedState(banner, scope.message);
        return;
      }
      response = await dispatchApi(
        `api/v1/participant/studies/${encodeURIComponent(scope.studyKey)}/consent/liveness`,
        {
          method: "POST",
          body: JSON.stringify({
            tenant_key: scope.tenantKey,
            study_key: scope.studyKey,
            site_key: scope.siteKey,
            participant_key: scope.participantKey,
            video_frames: framesToSubmit,
            challenge_id: "blink-and-center",
          }),
        }
      );
    }

    const rawToken = response?.liveness_token ?? response?.livenessToken ?? "";
    const tokenValue = typeof rawToken === "string" ? rawToken.trim() : "";
    const isSyntheticToken = tokenValue.startsWith("mock_liveness_token_");
    const responseStatus =
      typeof response?.status === "string"
        ? response.status.trim().toUpperCase()
        : "";
    const isLiveFlag = response?.is_live === true || response?.isLive === true;
    const antiSpoofScore =
      response?.anti_spoof_score ?? response?.antiSpoofScore;

    if (responseStatus === "UNAVAILABLE") {
      setLivenessBlockedState(banner, LIVE_VERIFIER_UNAVAILABLE_GUIDANCE);
      return;
    }

    const hasPassingScore =
      antiSpoofScore === undefined ||
      (typeof antiSpoofScore === "number" &&
        Number.isFinite(antiSpoofScore) &&
        antiSpoofScore >= 0.8 &&
        antiSpoofScore <= 1.0);
    const hasVerifiedStatus =
      responseStatus === "" || responseStatus === "VERIFIED";

    if (
      response &&
      isLiveFlag &&
      hasVerifiedStatus &&
      hasPassingScore &&
      tokenValue.length > 0 &&
      (demoMode || !isSyntheticToken)
    ) {
      const resolvedExpiresAt =
        response.expires_at ||
        response.expires_at_utc ||
        response.expiresAtUtc ||
        new Date(Date.now() + 15 * 60 * 1000).toISOString();
      state.consentLivenessToken = tokenValue;
      state.consentLivenessExpiresAt = resolvedExpiresAt;
      state.livenessVerified = !isConsentLivenessExpired();
      scheduleLivenessExpiryCheck(resolvedExpiresAt);

      if (state.livenessVerified && banner) {
        banner.setAttribute("role", "status");
        banner.setAttribute("aria-live", "polite");
        banner.textContent =
          "Camera check complete — identity confirmed for the next 15 minutes.";
        banner.style.display = "block";
        banner.style.backgroundColor = "var(--semantic-color-success-bg-soft)";
        banner.style.color = "var(--semantic-color-success-dark)";
        banner.style.border = "1px solid var(--semantic-color-success)";
      }
      if (state.livenessVerified && state.consentPassed) {
        setConsentActiveStep(4);
      }
    } else {
      setLivenessBlockedState(banner, LIVE_VERIFICATION_FAILED_GUIDANCE);
      return;
    }

    const btnSign =
      typeof document !== "undefined"
        ? document.getElementById("btn-trigger-consent-sign")
        : null;
    if (btnSign) {
      btnSign.disabled = !(
        state.consentPassed &&
        state.livenessVerified &&
        !isConsentLivenessExpired()
      );
    }

    renderConsentUI();
  } catch (err) {
    const isVerifierUnavailable =
      err?.status === 503 ||
      err?.code === "BEACON.LIVENESS_UNAVAILABLE" ||
      err?.code === "M.Intelligence.BiometricLiveness.Unavailable";
    setLivenessBlockedState(
      banner,
      isVerifierUnavailable
        ? LIVE_VERIFIER_UNAVAILABLE_GUIDANCE
        : LIVE_VERIFICATION_FAILED_GUIDANCE
    );
  }
}

export async function submitConsentAnswers() {
  const check = state.consentCheck;
  if (!check) return;

  const banner = document.getElementById("comprehension-status-banner");
  if (banner) banner.style.display = "none";

  let allValid = true;
  const answers = {};

  check.questions.forEach((q) => {
    const val =
      document.querySelector(`input[name="${q.id}"]:checked`)?.value || "";

    // Clear previous errors
    clearFieldInvalid(q.id);

    const fieldMeta = {
      id: q.id,
      label: q.text,
      validation: { required: true },
    };

    const res = validateField(fieldMeta, val);
    if (!res.valid) {
      allValid = false;
      markFieldInvalid(q.id, res.message);
    }
    answers[q.id] = val;
  });

  if (!allValid) {
    const incompleteMsg =
      "Please answer all comprehension questions before submitting.";
    if (banner) {
      banner.setAttribute("role", "alert");
      banner.setAttribute("aria-live", "assertive");
      banner.textContent = incompleteMsg;
      banner.style.display = "block";
      banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
      banner.style.color = "var(--semantic-color-error-text-dark)";
      banner.style.border = "1px solid var(--semantic-color-error)";
    }
    showToast(incompleteMsg, { variant: "error" });
    return;
  }

  // Shape submission payload using ui helper
  shapeComprehensionAnswers(
    state.session.userId,
    answers,
    "Comprehension verification check submission"
  );

  try {
    let resultResponse;

    if (isAuthenticatedSession()) {
      const scope = await ensureLiveParticipantScope(dispatchApi);
      if (!scope.ok) {
        showToast(scope.message, { variant: "error" });
        return;
      }
      const tpl = state.consentContent || {};
      resultResponse = await dispatchApi(
        `api/v1/participant/studies/${encodeURIComponent(scope.studyKey)}/consent/comprehension`,
        {
          method: "POST",
          body: JSON.stringify({
            tenant_key: scope.tenantKey,
            study_key: scope.studyKey,
            participant_key: scope.participantKey,
            template_code: tpl.template_code || tpl.template_id || "ICF-MAIN",
            consent_revision:
              tpl.consent_revision || `v${tpl.version_index ?? 1}.0`,
            locale: tpl.locale || tpl.language_code || state.consentLanguage,
            document_digest_sha256:
              tpl.document_digest_sha256 || tpl.digest_sha256 || "",
            answers,
          }),
        }
      );
    } else if (allowUnbackedAction("Consent comprehension verification")) {
      // Explicit demo mode local evaluation
      let correct = 0;
      Object.entries(check.expected_answers).forEach(([qid, expected]) => {
        if (answers[qid] === expected) {
          correct += 1;
        }
      });
      const minRequired = check.threshold_policy.min_correct;
      const passed = correct >= minRequired;
      resultResponse = {
        passed,
        score: (correct / check.questions.length) * 100,
        attestation_token: passed
          ? `demo_comprehension_token_${Date.now()}`
          : null,
        next_step: passed ? "sign_consent" : "retry_checks",
        message: passed
          ? "Congratulations! You have passed the comprehension check and can proceed to the camera check."
          : `You got ${correct} out of ${check.questions.length} questions correct. The passing threshold is ${minRequired}. Please review the material and try again.`,
      };
    } else {
      throw new Error(
        "Consent comprehension verification service is unavailable while unauthenticated or offline."
      );
    }

    // Interpret using ui helper (also supports EdgeComprehensionAttemptOutcome fields)
    const normalizedOutcome = {
      ...resultResponse,
      passed: Boolean(resultResponse?.passed),
      message:
        resultResponse?.message ||
        resultResponse?.failure_detail ||
        resultResponse?.failureDetail ||
        (resultResponse?.passed
          ? "Understanding check passed. You may now continue to the quick camera check."
          : "Some answers did not match the consent document. Please review the study clauses and try again."),
    };
    const decision = interpretComprehensionResult(normalizedOutcome);
    state.consentPassed = decision.canSign;
    state.consentComprehensionToken = decision.canSign
      ? resultResponse?.attestation_token ||
        resultResponse?.attestationToken ||
        null
      : null;

    // Display banner
    if (banner) {
      banner.style.display = "block";
      if (decision.canSign) {
        banner.setAttribute("role", "status");
        banner.setAttribute("aria-live", "polite");
        banner.textContent = decision.message;
        banner.style.backgroundColor = "var(--semantic-color-success-bg-soft)";
        banner.style.color = "var(--semantic-color-success-dark)";
        banner.style.border = "1px solid var(--semantic-color-success)";
        setConsentActiveStep(3);
      } else {
        banner.setAttribute("role", "alert");
        banner.setAttribute("aria-live", "assertive");
        banner.innerHTML = "";
        const msgSpan = document.createElement("span");
        msgSpan.textContent = decision.message;
        banner.appendChild(msgSpan);
        const reviewBtn = document.createElement("button");
        reviewBtn.type = "button";
        reviewBtn.id = "btn-review-clause-remediation";
        reviewBtn.className = "consent-remediation-link";
        reviewBtn.textContent = "Review consent clauses";
        reviewBtn.addEventListener("click", () => {
          setConsentActiveStep(1, { focus: false });
          void handoffFocus(
            ["#consent-clauses-container", "#consent-step-1-heading"],
            {
              scrollIfOffscreen: true,
            }
          );
        });
        banner.appendChild(reviewBtn);
        banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
        banner.style.color = "var(--semantic-color-error-text-dark)";
        banner.style.border = "1px solid var(--semantic-color-error)";
      }
    }

    // Refresh UI triggers
    renderConsentUI();
  } catch (err) {
    state.consentPassed = false;
    state.consentComprehensionToken = null;
    const msg = "Answers submission failed: " + (err.message || err);
    if (banner) {
      banner.setAttribute("role", "alert");
      banner.setAttribute("aria-live", "assertive");
      banner.textContent = msg;
      banner.style.display = "block";
      banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
      banner.style.color = "var(--semantic-color-error-text-dark)";
      banner.style.border = "1px solid var(--semantic-color-error)";
    }
    showToast(msg, { variant: "error" });
    renderConsentUI();
  }
}
