<template>
  <section
    id="view-consent"
    class="portal-view consent-shell"
    :class="{ active: ui.currentView === 'view-consent' }"
    :hidden="ui.currentView !== 'view-consent'"
    :inert="ui.currentView !== 'view-consent' || undefined"
    :role="hasConsentTab ? 'tabpanel' : 'region'"
    :aria-labelledby="hasConsentTab ? 'btn-tab-btn-consent' : undefined"
    :aria-label="hasConsentTab ? undefined : 'My Informed Consent Review'"
    tabindex="0"
  >
    <!-- Compact Header & Persistent Language Selector -->
    <header class="consent-top-bar">
      <div class="consent-top-bar-title">
        <h1 id="consent-view-heading" tabindex="-1">Informed Consent</h1>
        <p class="consent-subtitle">
          Review the study information, confirm your understanding, complete a
          quick camera check, and sign.
        </p>
      </div>
      <div class="consent-lang-control">
        <label for="consent-lang-selector" class="consent-lang-label">
          Language
        </label>
        <select
          id="consent-lang-selector"
          :value="consent.consentLanguage"
          class="consent-lang-select"
          style="min-height: var(--touch-target-min)"
        >
          <option
            v-for="opt in localeOptions"
            :key="opt.code"
            :value="opt.code"
          >
            {{ opt.label }}
          </option>
        </select>
      </div>
    </header>

    <div
      id="consent-lang-announcement"
      class="sr-only"
      role="status"
      aria-live="polite"
    >
      {{ consent.consentLanguageAnnouncement }}
    </div>

    <!-- Loading indicator -->
    <div id="consent-loading" class="loading-state" style="display: none">
      Loading informed consent details...
    </div>

    <!-- Failure container -->
    <div
      id="consent-failure"
      class="card consent-error-card"
      style="display: none"
    >
      <p class="consent-error-title">Failed to load consent form.</p>
      <p id="consent-error-msg" class="consent-error-detail">Unknown error</p>
      <button
        id="btn-retry-consent"
        type="button"
        class="btn consent-btn-emerald"
      >
        Retry
      </button>
    </div>

    <!-- Guided 4-Step Consent Flow -->
    <div id="consent-content-wrapper" style="display: none">
      <!-- Horizontal 4-Step Progress Indicator -->
      <nav
        v-show="!consent.consentSigned"
        aria-label="Consent progress"
        class="consent-stepper-nav"
      >
        <ol class="consent-stepper-list">
          <li
            v-for="step in steps"
            :key="step.number"
            class="consent-stepper-item"
            :class="{
              'is-active': consent.consentActiveStep === step.number,
              'is-complete': step.completed,
            }"
          >
            <button
              :id="`consent-step-tab-${step.number}`"
              type="button"
              class="consent-stepper-btn"
              :aria-current="
                consent.consentActiveStep === step.number ? 'step' : undefined
              "
              @click="goToStep(step.number)"
            >
              <span class="consent-stepper-num" aria-hidden="true">
                <ClinicalIcon v-if="step.completed" name="check" :size="14" />
                <template v-else>{{ step.number }}</template>
              </span>
              <span class="consent-stepper-label">{{ step.label }}</span>
            </button>
          </li>
        </ol>
      </nav>

      <!-- Step 1: Review Informed Consent Document -->
      <div
        v-show="!consent.consentSigned && consent.consentActiveStep === 1"
        id="consent-review-step"
        class="consent-step-surface"
      >
        <div class="consent-doc-header">
          <h2 id="consent-step-1-heading" tabindex="-1" class="sr-only">
            Step 1 of 4: Review Informed Consent
          </h2>
          <h2 id="consent-template-title" class="consent-doc-title">
            Informed Consent Form
          </h2>
          <div id="consent-metadata-display" class="consent-metadata-row">
            <!-- Dynamically populated template metadata -->
          </div>
        </div>

        <div
          id="consent-clauses-container"
          tabindex="-1"
          class="consent-clauses-list"
        >
          <!-- Dynamically populated clauses -->
        </div>

        <div class="consent-cta-bar">
          <button
            id="btn-consent-continue-check"
            type="button"
            class="btn consent-btn-emerald consent-cta-primary"
            @click="goToStep(2)"
          >
            Continue to Understanding Check
          </button>
        </div>
      </div>

      <!-- Step 2: Understanding Check -->
      <div
        id="consent-comprehension-card"
        class="consent-step-surface"
        :class="{ 'is-step-hidden': consent.consentActiveStep !== 2 }"
        tabindex="-1"
      >
        <h2
          id="consent-step-2-heading"
          tabindex="-1"
          class="consent-step-heading"
        >
          <ClinicalIcon name="book-open" :size="20" />
          <span>Understanding Check</span>
        </h2>
        <p class="consent-step-intro">
          Answer these brief questions to confirm the key study details,
          benefits, and your right to withdraw at any time.
        </p>

        <div
          id="comprehension-status-banner"
          class="consent-status-banner"
          style="display: none"
          role="status"
          aria-live="polite"
        >
          <!-- Success / Failure live statuses -->
        </div>

        <div id="consent-questions-container" class="consent-questions-wrap">
          <!-- Dynamically rendered questions -->
        </div>

        <div class="consent-cta-bar">
          <button
            id="btn-consent-back-review"
            type="button"
            class="btn btn-secondary consent-cta-back"
            @click="goToStep(1)"
          >
            Back to Review
          </button>
          <button
            id="btn-submit-consent-answers"
            type="button"
            class="btn consent-btn-emerald consent-cta-primary"
          >
            Verify &amp; Continue
          </button>
        </div>
      </div>

      <!-- Step 3: Camera Identity Check -->
      <div
        id="consent-liveness-card"
        class="consent-step-surface"
        :class="{ 'is-step-hidden': consent.consentActiveStep !== 3 }"
        tabindex="-1"
      >
        <h2
          id="consent-step-3-heading"
          tabindex="-1"
          class="consent-step-heading"
        >
          <ClinicalIcon name="video" :size="20" />
          <span>Quick Camera Check</span>
        </h2>
        <p class="consent-step-intro">
          Complete a brief camera check to confirm it is really you signing.
          Your camera preview stays strictly in temporary memory and no photos
          or videos are saved.
        </p>

        <div
          id="liveness-status-banner"
          class="consent-status-banner"
          style="display: none"
          role="status"
          aria-live="polite"
        >
          <!-- Success / Failure live statuses -->
        </div>

        <div id="liveness-camera-simulator" class="consent-camera-frame">
          <div class="consent-camera-icon">
            <ClinicalIcon name="camera" :size="24" />
          </div>
          <p class="consent-camera-title">
            {{
              isDemo
                ? "Simulated Camera Preview (Demo Mode)"
                : hasLiveCameraSupport
                  ? "Camera Ready for Quick Check"
                  : "Live Camera Verification Unavailable"
            }}
          </p>
          <p class="consent-camera-hint">
            {{
              isDemo
                ? "Select Complete Camera Check to preview verification in demo mode."
                : hasLiveCameraSupport
                  ? "Center your face in view, then select Complete Camera Check and allow camera access."
                  : "Signing remains locked until verified. Ask your study coordinator to complete an in-person or video check with you."
            }}
          </p>
        </div>

        <p id="liveness-coordinator-guidance" class="consent-coordinator-note">
          Need help with your camera? Ask your study coordinator to complete an
          in-person or video check with you.
        </p>

        <div class="consent-cta-bar">
          <button
            id="btn-consent-back-check"
            type="button"
            class="btn btn-secondary consent-cta-back"
            @click="goToStep(2)"
          >
            Back
          </button>
          <button
            id="btn-verify-liveness"
            type="button"
            class="btn consent-btn-emerald consent-cta-primary"
          >
            Complete Camera Check
          </button>
        </div>
      </div>

      <!-- Step 4: Electronic Signature -->
      <div
        id="consent-signature-card"
        class="consent-step-surface"
        :class="{ 'is-step-hidden': consent.consentActiveStep !== 4 }"
        tabindex="-1"
      >
        <h2
          id="consent-step-4-heading"
          tabindex="-1"
          class="consent-step-heading"
        >
          <ClinicalIcon name="file-signature" :size="20" />
          <span>Electronic Signature</span>
        </h2>
        <p class="consent-step-intro">
          By signing this informed consent, you confirm that you have reviewed
          the study document, passed the understanding and camera checks, and
          voluntarily agree to participate.
        </p>

        <div
          id="consent-sign-readiness-hint"
          class="consent-readiness-hint"
          role="status"
          aria-live="polite"
        >
          Before you can sign, please finish
          <ClinicalAnchorLink
            id="link-jump-comprehension"
            href="#consent-comprehension-card"
            class="consent-step-link"
            >Step 2: Understanding Check</ClinicalAnchorLink
          >
          and
          <ClinicalAnchorLink
            id="link-jump-liveness"
            href="#consent-liveness-card"
            class="consent-step-link"
            >Step 3: Camera Check</ClinicalAnchorLink
          >.
        </div>

        <div class="consent-cta-bar">
          <button
            id="btn-consent-back-camera"
            type="button"
            class="btn btn-secondary consent-cta-back"
            @click="goToStep(3)"
          >
            Back
          </button>
          <button
            id="btn-trigger-consent-sign"
            type="button"
            class="btn consent-btn-emerald consent-cta-primary"
            aria-describedby="consent-sign-readiness-hint"
            disabled
          >
            Sign Consent Form
          </button>
        </div>
      </div>

      <!-- Confirmed Receipt Card -->
      <div
        id="consent-signed-card"
        class="consent-receipt-surface"
        style="display: none"
      >
        <h2
          id="consent-signed-heading"
          tabindex="-1"
          class="consent-receipt-heading"
        >
          <ClinicalIcon name="check" :size="20" />
          <span>Informed Consent Signed &amp; Archived</span>
        </h2>
        <p class="consent-receipt-intro">
          Your electronic signature has been verified and recorded in the study
          audit log.
        </p>
        <dl class="consent-receipt-details">
          <div class="consent-receipt-row">
            <dt>Document</dt>
            <dd>
              {{
                consent.consentSignedReceipt?.templateTitle ||
                consent.consentContent?.template_name ||
                "Main Informed Consent Form"
              }}
            </dd>
          </div>
          <div class="consent-receipt-row">
            <dt>Signed Revision</dt>
            <dd id="consent-signed-revision">
              {{
                consent.consentSignedReceipt?.revision ||
                consent.consentContent?.consent_revision ||
                "v1.0"
              }}
            </dd>
          </div>
          <div class="consent-receipt-row">
            <dt>Signed Timestamp</dt>
            <dd id="consent-signed-timestamp">
              {{ signedTimestampDisplay }}
            </dd>
          </div>
        </dl>
      </div>
    </div>
  </section>
</template>

<script setup>
import { computed, onMounted } from "vue";
import { ClinicalAnchorLink, ClinicalIcon } from "ui";
import {
  ensureConsentLivenessFresh,
  isConsentLivenessExpired,
  loadConsentDetails,
  renderConsentUI,
  submitConsentAnswers,
  verifyBiometricLiveness,
} from "../features/consent.js";
import { openSignatureModal } from "../features/signature.js";

import {
  formatLocalReceiptTimestamp,
  setConsentActiveStep,
} from "../features/consent-edge.js";
import { isScreenAvailable } from "../router/availability.js";
import { useConsentStore } from "../stores/consent.js";
import { useSessionStore } from "../stores/session.js";
import { useUiStore } from "../stores/ui.js";
import { isDemoModeActive } from "../utils/demoMode.js";

const ui = useUiStore();
const consent = useConsentStore();
const session = useSessionStore();

const ALL_LOCALE_LABELS = {
  en: "English (en)",
  es: "Español (es)",
  nl: "Nederlands (nl)",
  fr: "Français (fr)",
};

const localeOptions = computed(() => {
  const supported =
    Array.isArray(consent.consentSupportedLocales) &&
    consent.consentSupportedLocales.length > 0
      ? consent.consentSupportedLocales
      : ["en", "es", "nl", "fr"];
  return supported.map((code) => ({
    code,
    label: ALL_LOCALE_LABELS[code] || code,
  }));
});

const steps = computed(() => [
  {
    number: 1,
    label: "Review",
    completed: consent.consentActiveStep > 1 || consent.consentPassed,
  },
  {
    number: 2,
    label: "Check",
    completed: Boolean(consent.consentPassed),
  },
  {
    number: 3,
    label: "Camera",
    completed: Boolean(consent.livenessVerified),
  },
  {
    number: 4,
    label: "Sign",
    completed: Boolean(consent.consentSigned),
  },
]);

const signedTimestampDisplay = computed(() => {
  if (consent.consentSignedReceipt?.signedAtLocal) {
    return consent.consentSignedReceipt.signedAtLocal;
  }
  return formatLocalReceiptTimestamp().formatted;
});

function goToStep(stepNumber) {
  setConsentActiveStep(stepNumber, { focus: true });
}

const isDemo = computed(() => {
  void session.session?.isDemoMode;
  return isDemoModeActive();
});

const hasLiveCameraSupport = computed(
  () => typeof globalThis.navigator?.mediaDevices?.getUserMedia === "function"
);

const hasConsentTab = computed(() => {
  void session.session?.isDemoMode;
  void session.session?.token;
  void session.session?.userId;
  void session.session?.isOfflineMode;
  return isDemoModeActive() || isScreenAvailable("consent");
});

onMounted(() => {
  const bindOnce = (id, eventName, handler) => {
    const el = document.getElementById(id);
    if (el && !el.dataset.consentBound) {
      el.dataset.consentBound = "true";
      el.addEventListener(eventName, handler);
    }
  };
  bindOnce("consent-lang-selector", "change", () => {
    void loadConsentDetails();
  });
  bindOnce("btn-retry-consent", "click", () => {
    void loadConsentDetails();
  });
  bindOnce("btn-submit-consent-answers", "click", () => {
    void submitConsentAnswers();
  });
  bindOnce("btn-verify-liveness", "click", () => {
    void verifyBiometricLiveness(false);
  });
  bindOnce("btn-trigger-consent-sign", "click", () => {
    if (isConsentLivenessExpired()) {
      ensureConsentLivenessFresh();
      return;
    }
    openSignatureModal("consent");
  });
  if (consent.consentContent) {
    renderConsentUI();
  }
});
</script>
