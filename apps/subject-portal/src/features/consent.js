// 5. My Consent: approved content, comprehension check and consent signing.
import { watch } from "vue";
import {
  handoffFocus,
  interpretComprehensionResult,
  normalizeApprovedConsent,
  shapeComprehensionAnswers,
  validateField,
} from "ui";

import { dispatchApi, isAuthenticatedSession } from "../api/client.js";
import {
  MOCK_APPROVED_CONTENT,
  MOCK_COMPREHENSION_CHECK,
} from "../data/mock-data.js";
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

  if (langSelector && langSelector.value) {
    state.consentLanguage = langSelector.value;
  } else if (!state.consentLanguage) {
    state.consentLanguage = "en";
  }

  try {
    if (isAuthenticatedSession()) {
      // Fetch dynamic approved composed content from secure microservice
      state.consentContent = await dispatchApi(
        `api/v1/econsent/templates/template-icf/approved-content?language_code=${state.consentLanguage}`
      );
      state.consentCheck = await dispatchApi(
        `api/v1/econsent/templates/template-icf/versions/1/comprehension-checks`
      );
    } else if (isDemoModeActive()) {
      // Explicit demo mode fallback using language matched synthetic structures
      const localApproved = JSON.parse(JSON.stringify(MOCK_APPROVED_CONTENT));
      localApproved.language_code = state.consentLanguage;
      if (state.consentLanguage === "es") {
        localApproved.template_name =
          "Formulario de Consentimiento Informado Principal";
        localApproved.clauses = [
          {
            clause_id: "clause-risk",
            title: "Riesgos y Efectos Secundarios",
            text: "Existe el riesgo de dolor de cabeza leve y temporal.",
            version_index: 1,
          },
          {
            clause_id: "clause-benefit",
            title: "Beneficios Esperados",
            text: "Recibirá monitoreo médico experto y una posible mejoría de los síntomas.",
            version_index: 1,
          },
        ];
      }
      state.consentContent = localApproved;
      state.consentCheck = JSON.parse(JSON.stringify(MOCK_COMPREHENSION_CHECK));
    } else {
      state.consentContent = null;
      state.consentCheck = null;
      throw new Error(
        "Please sign in with an active study connection to access your electronic consent documents."
      );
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
    <div class="clause-view-box" style="border: 1px solid var(--semantic-color-border); padding: 16px; border-radius: 6px; background: var(--semantic-color-surface);">
      <h3 style="margin-top: 0; font-size: 16px; color: var(--semantic-color-text); border-bottom: 1px dashed var(--semantic-color-border); padding-bottom: 6px;">${sec.title}</h3>
      <p style="margin: 0; font-size: 14px;">${sec.content}</p>
    </div>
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
    hintEl.innerHTML = `Before you can sign, please finish both quick checks above: <a href="#consent-comprehension-card" id="link-jump-comprehension" class="consent-step-link">Step 1: Quick Understanding Check</a> and <a href="#consent-liveness-card" id="link-jump-liveness" class="consent-step-link">Step 2: Quick Camera Check</a>.`;
  } else if (!state.consentPassed) {
    hintEl.innerHTML = `Almost ready to sign! Please finish <a href="#consent-comprehension-card" id="link-jump-comprehension" class="consent-step-link">Step 1: Quick Understanding Check</a>.`;
  } else {
    hintEl.innerHTML = `Almost ready to sign! Please finish <a href="#consent-liveness-card" id="link-jump-liveness" class="consent-step-link">Step 2: Quick Camera Check</a>.`;
  }

  const bindStepJump = (linkId, targetId) => {
    const linkEl = document.getElementById(linkId);
    if (!linkEl) return;
    linkEl.addEventListener("click", (event) => {
      event.preventDefault();
      void handoffFocus(() => document.getElementById(targetId), {
        scrollIfOffscreen: true,
      });
    });
  };

  bindStepJump("link-jump-comprehension", "consent-comprehension-card");
  bindStepJump("link-jump-liveness", "consent-liveness-card");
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

async function loadDemoCameraCheckFrames() {
  if (!isDemoBuild() && import.meta.env?.MODE !== "test") {
    return [];
  }
  const { DEMO_CAMERA_CHECK_PNG_FRAMES } = await import("demo-fixtures/mocks");
  return Array.isArray(DEMO_CAMERA_CHECK_PNG_FRAMES)
    ? DEMO_CAMERA_CHECK_PNG_FRAMES
    : [];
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

    const demoFrameSet = new Set(await loadDemoCameraCheckFrames());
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

  const demoMode = isDemoModeActive();

  try {
    let response;
    if (demoMode) {
      const demoFrames = [...(await loadDemoCameraCheckFrames())];
      if (demoFrames.length === 0) {
        setLivenessBlockedState(banner, LIVE_CAMERA_UNAVAILABLE_GUIDANCE);
        return;
      }

      if (isAuthenticatedSession()) {
        response = await dispatchApi("api/v1/ai/biometrics/verify-liveness", {
          method: "POST",
          body: JSON.stringify({
            subject_pseudonym: state.session.userId,
            video_frames: demoFrames,
            fallback_mode: false,
          }),
        });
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

      response = await dispatchApi("api/v1/ai/biometrics/verify-liveness", {
        method: "POST",
        body: JSON.stringify({
          subject_pseudonym: state.session.userId,
          video_frames: liveFrames,
          fallback_mode: false,
        }),
      });
    }

    const tokenValue =
      typeof response?.liveness_token === "string"
        ? response.liveness_token.trim()
        : "";
    const isSyntheticToken = tokenValue.startsWith("mock_liveness_token_");
    const responseStatus =
      typeof response?.status === "string"
        ? response.status.trim().toUpperCase()
        : "";

    if (responseStatus === "UNAVAILABLE") {
      setLivenessBlockedState(banner, LIVE_VERIFIER_UNAVAILABLE_GUIDANCE);
      return;
    }

    const hasPassingScore =
      response?.anti_spoof_score === undefined ||
      (typeof response.anti_spoof_score === "number" &&
        Number.isFinite(response.anti_spoof_score) &&
        response.anti_spoof_score >= 0.8 &&
        response.anti_spoof_score <= 1.0);
    const hasVerifiedStatus =
      responseStatus === "" || responseStatus === "VERIFIED";

    if (
      response &&
      response.is_live === true &&
      hasVerifiedStatus &&
      hasPassingScore &&
      tokenValue.length > 0 &&
      (demoMode || !isSyntheticToken)
    ) {
      const resolvedExpiresAt =
        response.expires_at ||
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
  const payload = shapeComprehensionAnswers(
    state.session.userId,
    answers,
    "Comprehension verification check submission"
  );

  try {
    let resultResponse;

    if (isAuthenticatedSession()) {
      resultResponse = await dispatchApi(
        "api/v1/econsent/templates/template-icf/versions/1/submit-answers",
        {
          method: "POST",
          body: JSON.stringify(payload),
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
        next_step: passed ? "sign_consent" : "retry_checks",
        message: passed
          ? "Congratulations! You have passed the comprehension check and can proceed to sign the consent form."
          : `You got ${correct} out of ${check.questions.length} questions correct. The passing threshold is ${minRequired}. Please review the material and try again.`,
      };
    } else {
      throw new Error(
        "Consent comprehension verification service is unavailable while unauthenticated or offline."
      );
    }

    // Interpret using ui helper
    const decision = interpretComprehensionResult(resultResponse);
    state.consentPassed = decision.canSign;

    // Display banner
    if (banner) {
      banner.textContent = decision.message;
      banner.style.display = "block";
      if (decision.canSign) {
        banner.setAttribute("role", "status");
        banner.setAttribute("aria-live", "polite");
        banner.style.backgroundColor = "var(--semantic-color-success-bg-soft)";
        banner.style.color = "var(--semantic-color-success-dark)";
        banner.style.border = "1px solid var(--semantic-color-success)";
      } else {
        banner.setAttribute("role", "alert");
        banner.setAttribute("aria-live", "assertive");
        banner.style.backgroundColor = "var(--semantic-color-error-bg-soft)";
        banner.style.color = "var(--semantic-color-error-text-dark)";
        banner.style.border = "1px solid var(--semantic-color-error)";
      }
    }

    // Refresh UI triggers
    renderConsentUI();
  } catch (err) {
    state.consentPassed = false;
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
