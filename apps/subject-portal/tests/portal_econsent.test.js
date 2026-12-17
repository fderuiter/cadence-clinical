// Verified Portal eConsent Gating and Credential Hygiene Tests
import "fake-indexeddb/auto";
import { describe, it, expect, beforeEach, vi } from "vitest";

beforeEach(async () => {
  window.__MOCK_TEST_ENV__ = true;
  document.head.innerHTML = `<link rel="manifest" href="/subject-portal/manifest.json" />`;
  document.body.innerHTML = `
    <div id="app">
      <nav class="portal-navigation">
        <ul class="nav-tabs">
          <li id="tab-btn-tasks" class="nav-item"><button type="button">My Tasks</button></li>
          <li id="tab-btn-compliance" class="nav-item"><button type="button">My Compliance</button></li>
          <li id="tab-btn-inbox" class="nav-item"><button type="button">My Inbox <span id="unread-count">0</span></button></li>
          <li id="tab-btn-consent" class="nav-item"><button type="button">My Consent</button></li>
        </ul>
        <span id="session-subject-id">subject_001</span>
      </nav>

      <main class="portal-main">
        <!-- Tasks View -->
        <section id="view-tasks" class="portal-view">
          <div id="tasks-loading" style="display: none;"></div>
          <div id="tasks-failure" style="display: none;">
            <span id="tasks-error-msg"></span>
            <button type="button" id="btn-retry-tasks">Retry</button>
          </div>
          <div id="tasks-list-container"></div>
          <div id="sync-queue-list"></div>
          <div id="sync-queue-status-text"></div>
          <button type="button" id="btn-sync-now">Sync</button>
        </section>

        <!-- Compliance View -->
        <section id="view-compliance" class="portal-view">
          <div id="compliance-loading" style="display: none;"></div>
          <div id="compliance-failure" style="display: none;">
            <span id="compliance-error-msg"></span>
            <button type="button" id="btn-retry-compliance">Retry</button>
          </div>
          <div class="grid-layout">
            <div id="compliance-rate-pct">0%</div>
            <div id="compliance-completed-count">0</div>
            <div id="compliance-pending-count">0</div>
            <div id="compliance-overdue-count">0</div>
            <table>
              <tbody id="compliance-history-tbody"></tbody>
            </table>
          </div>
        </section>

        <!-- Inbox View -->
        <section id="view-inbox" class="portal-view">
          <div id="inbox-loading" style="display: none;"></div>
          <div id="inbox-failure" style="display: none;">
            <span id="inbox-error-msg"></span>
            <button type="button" id="btn-retry-inbox">Retry</button>
          </div>
          <div id="inbox-container"></div>
        </section>

        <!-- Consent View -->
        <section id="view-consent" class="portal-view">
          <select id="consent-lang-selector">
            <option value="en">English (en)</option>
            <option value="es">Español (es)</option>
          </select>
          <span id="consent-status-badge" class="status-pill pending">Pending Check</span>

          <div id="consent-loading" style="display: none;">Loading...</div>
          <div id="consent-failure" style="display: none;">
            <span id="consent-error-msg"></span>
            <button type="button" id="btn-retry-consent">Retry</button>
          </div>

          <div id="consent-content-wrapper" style="display: none;">
            <h3 id="consent-template-title"></h3>
            <div id="consent-metadata-display"></div>
            <div id="consent-clauses-container"></div>

            <div id="consent-comprehension-card">
              <div id="comprehension-status-banner" style="display: none;" role="status" aria-live="polite"></div>
              <div id="consent-questions-container"></div>
              <button type="button" id="btn-submit-consent-answers">Submit Answers</button>
            </div>

            <div id="consent-liveness-card">
              <div id="liveness-status-banner" style="display: none;" role="status" aria-live="polite"></div>
              <button type="button" id="btn-verify-liveness">Verify Liveness</button>
            </div>

            <div id="consent-signature-card">
              <button type="button" id="btn-trigger-consent-sign" disabled>Sign Consent</button>
            </div>
          </div>
        </section>
      </main>

      <!-- Signature Modal -->
      <div id="portal-sign-modal" style="display: none;" role="dialog" aria-modal="true" aria-labelledby="portal-modal-title">
        <div class="modal">
          <div class="modal-header" id="portal-modal-title">Electronic Signature Required</div>
          <div class="modal-body">
            <div id="modal-error-banner" style="display: none;" role="status" aria-live="polite"></div>
            <select id="sign-reason"></select>
            <textarea id="sign-reason-custom"></textarea>
            <input type="text" id="sign-username" />
            <input type="password" id="sign-password" />
          </div>
          <button type="button" id="btn-modal-cancel">Cancel</button>
          <button type="button" id="btn-modal-sign">Sign</button>
        </div>
      </div>

      <div id="portal-ledger-timeline"></div>
    </div>
  `;

  globalThis.fetch = vi.fn().mockImplementation(() =>
    Promise.resolve({
      ok: true,
      json: () => Promise.resolve({ status: "success" }),
    })
  );

  const portal = await import("../src/index.js");
  portal.state.session.userId = "subject_001";
  portal.state.session.token = null;
  portal.state.session.isOfflineMode = true;
  portal.state.session.isDemoMode = true;
  portal.state.consentLanguage = "en";
  portal.state.consentPassed = false;
  portal.state.consentSigned = false;
  portal.state.pendingSignableAction = null;
  portal.state.consentContent = null;
  portal.state.consentCheck = null;
  portal.state.consentLivenessToken = null;
  portal.state.livenessVerified = false;
  portal.state.ledgerBlocks = [];
});

describe("eConsent Patient Portal - Workflow and Gating Integration Tests", () => {
  it("verifies language selection drop-down re-fetches approved consent content", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();

    portal.showView("view-consent");
    expect(portal.state.consentLanguage).toBe("en");

    // Change language to Spanish (wait for async ConsentView to finish mounting)
    await vi.waitFor(() => {
      expect(document.getElementById("consent-lang-selector")).not.toBeNull();
    });
    const langSelect = document.getElementById("consent-lang-selector");
    langSelect.value = "es";
    langSelect.dispatchEvent(new Event("change"));

    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(portal.state.consentLanguage).toBe("es");
    expect(document.getElementById("consent-template-title").textContent).toBe(
      "Formulario de Consentimiento Informado Principal"
    );
  });

  it("gates the Sign action and keeps signature disabled until comprehension verification passes", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();

    portal.showView("view-consent");

    const btnTriggerSign = document.getElementById("btn-trigger-consent-sign");
    expect(btnTriggerSign.disabled).toBe(true);

    // Try submitting incorrect answers (forces failure)
    const qContainer = document.getElementById("consent-questions-container");
    expect(qContainer.innerHTML).toContain("q_headache");

    // Check wrong choices
    document.getElementById("q_headache_option_1").checked = true; // Nausea (wrong)
    document.getElementById("q_withdraw_option_1").checked = true; // No (wrong)

    await portal.submitConsentAnswers();

    // Check still blocked and failed status is shown
    expect(btnTriggerSign.disabled).toBe(true);
    expect(portal.state.consentPassed).toBe(false);

    const banner = document.getElementById("comprehension-status-banner");
    expect(banner.style.display).toBe("block");
    expect(banner.textContent).toContain(
      "Please review the material and try again"
    );

    // Now check correct choices
    document.getElementById("q_headache_option_0").checked = true; // Headache (correct)
    document.getElementById("q_withdraw_option_0").checked = true; // Yes (correct)

    await portal.submitConsentAnswers();

    // Comprehension check passed, but Sign button remains disabled until liveness check is complete
    expect(portal.state.consentPassed).toBe(true);
    expect(btnTriggerSign.disabled).toBe(true);
    expect(banner.textContent).toContain("Congratulations");

    // Perform liveness verification
    await portal.verifyBiometricLiveness();

    // Sign action should now be fully available
    expect(portal.state.livenessVerified).toBe(true);
    expect(portal.state.consentLivenessToken).toBeDefined();
    expect(btnTriggerSign.disabled).toBe(false);
  });

  it("performs biometric liveness verification and sets liveness token in state", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();
    await portal.loadConsentDetails();

    await portal.verifyBiometricLiveness(false);

    expect(portal.state.livenessVerified).toBe(true);
    expect(portal.state.consentLivenessToken).toContain("mock_liveness_token");
    expect(portal.state.consentLivenessToken).toContain("camera");

    const metadataDisplay = document.getElementById("consent-metadata-display");
    expect(metadataDisplay.textContent).toContain("Document Version:");
    expect(metadataDisplay.textContent).not.toContain("Version Index:");

    const livenessBanner = document.getElementById("liveness-status-banner");
    expect(livenessBanner.style.display).toBe("block");
    expect(livenessBanner.textContent).toContain("Camera check complete");
  });

  it("blocks direct study coordinator fallback in the participant portal and sends demo PNG frames in demo mode", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();
    await portal.loadConsentDetails();

    globalThis.fetch.mockClear();
    await portal.verifyBiometricLiveness(true);

    expect(portal.state.livenessVerified).toBe(false);
    expect(portal.state.consentLivenessToken).toBeNull();
    expect(globalThis.fetch).not.toHaveBeenCalled();

    const livenessBanner = document.getElementById("liveness-status-banner");
    expect(livenessBanner.style.display).toBe("block");
    expect(livenessBanner.textContent).toContain(
      "Coordinator identity checks can only be started by your study coordinator"
    );

    portal.state.session.token = "jwt-demo-subject-session";
    portal.state.session.isOfflineMode = false;
    portal.state.session.isDemoMode = true;
    globalThis.fetch.mockImplementationOnce((url, init) => {
      expect(String(url)).toContain("/api/v1/participant/studies/");
      expect(String(url)).toContain("/consent/liveness");
      expect(String(url)).not.toContain("/api/v1/ai/");
      const parsedBody = JSON.parse(init.body);
      expect(parsedBody.participant_key).toBe("subject_001");
      expect(Array.isArray(parsedBody.video_frames)).toBe(true);
      expect(parsedBody.video_frames.length).toBeGreaterThan(0);
      for (const frame of parsedBody.video_frames) {
        const bytes = Uint8Array.from(atob(frame), (c) => c.charCodeAt(0));
        expect(Array.from(bytes.slice(0, 8))).toEqual([
          0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
        ]);
      }
      return Promise.resolve({
        ok: true,
        json: () =>
          Promise.resolve({
            liveness_token: "demo-camera-token",
            is_live: true,
            anti_spoof_score: 0.98,
            expires_at_utc: new Date(Date.now() + 15 * 60 * 1000).toISOString(),
            status: "VERIFIED",
          }),
      });
    });

    await portal.verifyBiometricLiveness(false);
    expect(portal.state.livenessVerified).toBe(true);
    expect(portal.state.consentLivenessToken).toBe("demo-camera-token");
  });

  it("cannot report successful verification from simulation in production/non-demo mode and keeps signing gated with coordinator guidance until real consented camera capture succeeds", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();
    await portal.loadConsentDetails();

    portal.state.consentPassed = true;
    portal.state.session.userId = "subject_001";
    portal.state.session.token = "jwt-live-subject-session";
    portal.state.session.isOfflineMode = false;
    portal.state.session.isDemoMode = true; // Even if mutated, production runtime ignores simulation

    const previousMockTestEnv = window.__MOCK_TEST_ENV__;
    const originalMediaDevices = Object.getOwnPropertyDescriptor(
      globalThis.navigator,
      "mediaDevices"
    );

    vi.stubEnv("MODE", "production");
    vi.stubEnv("VITE_DEMO_MODE", "false");
    window.__MOCK_TEST_ENV__ = false;
    Object.defineProperty(globalThis.navigator, "mediaDevices", {
      configurable: true,
      value: undefined,
    });

    try {
      // 1. Production mode without camera device: never uses simulation or dispatches synthetic frames
      globalThis.fetch.mockClear();
      globalThis.fetch.mockImplementation(() =>
        Promise.resolve({
          ok: true,
          json: () =>
            Promise.resolve({
              liveness_token: "unexpected-simulated-token",
              is_live: true,
              anti_spoof_score: 0.99,
              expires_at: new Date(Date.now() + 15 * 60 * 1000).toISOString(),
              status: "VERIFIED",
            }),
        })
      );

      await portal.verifyBiometricLiveness(false);

      const btnSign = document.getElementById("btn-trigger-consent-sign");
      const livenessBanner = document.getElementById("liveness-status-banner");

      expect(portal.state.livenessVerified).toBe(false);
      expect(portal.state.consentLivenessToken).toBeNull();
      expect(btnSign.disabled).toBe(true);
      expect(globalThis.fetch).not.toHaveBeenCalled();
      expect(livenessBanner.style.display).toBe("block");
      expect(livenessBanner.getAttribute("role")).toBe("alert");
      expect(livenessBanner.textContent).toContain("study coordinator");

      // 2. Camera permission denied by participant: stays gated with coordinator guidance
      Object.defineProperty(globalThis.navigator, "mediaDevices", {
        configurable: true,
        value: {
          getUserMedia: vi
            .fn()
            .mockRejectedValue(new Error("NotAllowedError: Permission denied")),
        },
      });

      await portal.verifyBiometricLiveness(false);
      expect(portal.state.livenessVerified).toBe(false);
      expect(portal.state.consentLivenessToken).toBeNull();
      expect(btnSign.disabled).toBe(true);
      expect(globalThis.fetch).not.toHaveBeenCalled();
      expect(livenessBanner.textContent).toContain("study coordinator");

      // 3. Real consented getUserMedia + canvas PNG capture + verified backend token unlocks signing
      const livePngFrames = [
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC",
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgYGAAAAAEAAH2FzhVAAAAAElFTkSuQmCC",
      ];
      let frameIdx = 0;
      const stopTrack = vi.fn();
      const mockTrack = { stop: stopTrack };
      const getUserMediaMock = vi.fn().mockResolvedValue({
        getVideoTracks: () => [mockTrack],
        getTracks: () => [mockTrack],
      });
      Object.defineProperty(globalThis.navigator, "mediaDevices", {
        configurable: true,
        value: { getUserMedia: getUserMediaMock },
      });

      const playSpy = vi
        .spyOn(HTMLMediaElement.prototype, "play")
        .mockResolvedValue(undefined);
      const pauseSpy = vi
        .spyOn(HTMLMediaElement.prototype, "pause")
        .mockImplementation(() => {});
      const getContextSpy = vi
        .spyOn(HTMLCanvasElement.prototype, "getContext")
        .mockReturnValue({ drawImage: vi.fn() });
      const toDataUrlSpy = vi
        .spyOn(HTMLCanvasElement.prototype, "toDataURL")
        .mockImplementation(() => {
          const frame = livePngFrames[frameIdx % livePngFrames.length];
          frameIdx += 1;
          return `data:image/png;base64,${frame}`;
        });

      try {
        // 3a. Live mode rejects synthetic mock_liveness_token_* responses even if HTTP 200 is returned
        globalThis.fetch.mockImplementationOnce(() =>
          Promise.resolve({
            ok: true,
            json: () =>
              Promise.resolve({
                liveness_token: "mock_liveness_token_subject_001_camera_123",
                is_live: true,
                anti_spoof_score: 0.98,
                expires_at: new Date(Date.now() + 15 * 60 * 1000).toISOString(),
                status: "VERIFIED",
              }),
          })
        );

        await portal.verifyBiometricLiveness(false);
        expect(portal.state.livenessVerified).toBe(false);
        expect(portal.state.consentLivenessToken).toBeNull();
        expect(btnSign.disabled).toBe(true);
        expect(livenessBanner.textContent).toContain("study coordinator");

        // 3a-ii. Signature submission also blocks injected synthetic mock_liveness_token_* in production mode
        portal.state.consentLivenessToken =
          "mock_liveness_token_subject_001_camera_999";
        portal.state.livenessVerified = true;
        globalThis.fetch.mockClear();
        portal.openSignatureModal("consent");
        await portal.verifyAndSubmitSignature({
          username: "subject_001",
          password: "secret-pass", // pragma: allowlist secret
          meaningCode: "Enrollment Confirmation and Consent",
        });
        expect(portal.state.consentSigned).toBe(false);
        expect(portal.state.consentLivenessToken).toBeNull();
        expect(portal.state.livenessVerified).toBe(false);
        expect(globalThis.fetch).not.toHaveBeenCalled();
        portal.closeSignatureModal();

        // 3b. Unavailable server-side liveness verifier (503 M.Intelligence.BiometricLiveness.Unavailable) keeps signing gated and routes to coordinator
        globalThis.fetch.mockImplementationOnce(() =>
          Promise.resolve({
            ok: false,
            status: 503,
            json: () =>
              Promise.resolve({
                type: "https://cadence.clinical/errors/M.Intelligence.BiometricLiveness.Unavailable",
                title: "M.Intelligence.BiometricLiveness.Unavailable",
                status: 503,
                code: "M.Intelligence.BiometricLiveness.Unavailable",
                detail:
                  "Live camera biometric liveness verification is unavailable.",
              }),
          })
        );

        await portal.verifyBiometricLiveness(false);
        expect(portal.state.livenessVerified).toBe(false);
        expect(portal.state.consentLivenessToken).toBeNull();
        expect(btnSign.disabled).toBe(true);
        expect(livenessBanner.style.display).toBe("block");
        expect(livenessBanner.getAttribute("role")).toBe("alert");
        expect(livenessBanner.textContent).toBe(
          portal.LIVE_VERIFIER_UNAVAILABLE_GUIDANCE
        );
        expect(livenessBanner.textContent).toContain("study coordinator");

        // 3c. Negative server-side liveness verdicts (400 REJECTED or below-threshold anti_spoof_score) keep signing gated with coordinator guidance
        globalThis.fetch.mockImplementationOnce(() =>
          Promise.resolve({
            ok: false,
            status: 400,
            json: () =>
              Promise.resolve({
                liveness_token: "",
                is_live: false,
                anti_spoof_score: 0.31,
                expires_at: new Date().toISOString(),
                status: "REJECTED",
              }),
          })
        );

        await portal.verifyBiometricLiveness(false);
        expect(portal.state.livenessVerified).toBe(false);
        expect(portal.state.consentLivenessToken).toBeNull();
        expect(btnSign.disabled).toBe(true);
        expect(livenessBanner.getAttribute("role")).toBe("alert");
        expect(livenessBanner.textContent).toContain("study coordinator");

        globalThis.fetch.mockImplementationOnce(() =>
          Promise.resolve({
            ok: true,
            json: () =>
              Promise.resolve({
                liveness_token: "unexpected-low-score-token",
                is_live: true,
                anti_spoof_score: 0.55,
                expires_at: new Date(Date.now() + 15 * 60 * 1000).toISOString(),
                status: "VERIFIED",
              }),
          })
        );

        await portal.verifyBiometricLiveness(false);
        expect(portal.state.livenessVerified).toBe(false);
        expect(portal.state.consentLivenessToken).toBeNull();
        expect(btnSign.disabled).toBe(true);
        expect(livenessBanner.textContent).toContain("study coordinator");

        // 3d. Verified live backend token unlocks signing and stops camera tracks immediately
        stopTrack.mockClear();
        getUserMediaMock.mockClear();
        globalThis.fetch.mockImplementationOnce((url, init) => {
          expect(String(url)).toContain("/api/v1/participant/studies/");
          expect(String(url)).toContain("/consent/liveness");
          expect(String(url)).not.toContain("/api/v1/ai/");
          const parsedBody = JSON.parse(init.body);
          expect(parsedBody.participant_key).toBe("subject_001");
          expect(parsedBody.video_frames).toEqual(livePngFrames);
          return Promise.resolve({
            ok: true,
            json: () =>
              Promise.resolve({
                liveness_token: "verified-live-camera-token",
                is_live: true,
                anti_spoof_score: 0.99,
                expires_at_utc: new Date(
                  Date.now() + 15 * 60 * 1000
                ).toISOString(),
                status: "VERIFIED",
              }),
          });
        });

        await portal.verifyBiometricLiveness(false);

        expect(getUserMediaMock).toHaveBeenCalledTimes(1);
        expect(stopTrack).toHaveBeenCalledTimes(1);
        expect(portal.state.livenessVerified).toBe(true);
        expect(portal.state.consentLivenessToken).toBe(
          "verified-live-camera-token"
        );
        expect(btnSign.disabled).toBe(false);
      } finally {
        playSpy.mockRestore();
        pauseSpy.mockRestore();
        getContextSpy.mockRestore();
        toDataUrlSpy.mockRestore();
      }
    } finally {
      window.__MOCK_TEST_ENV__ = previousMockTestEnv;
      vi.unstubAllEnvs();
      if (originalMediaDevices) {
        Object.defineProperty(
          globalThis.navigator,
          "mediaDevices",
          originalMediaDevices
        );
      } else {
        delete globalThis.navigator.mediaDevices;
      }
    }
  });

  it("verifies strict credential hygiene: cleans PIN/password inputs immediately on submit or cancel", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();

    portal.state.consentPassed = true;
    portal.state.livenessVerified = true;
    portal.state.consentLivenessToken = "mock-token-123";
    await portal.loadConsentDetails(); // Populates tpl and check structures correctly
    portal.renderConsentUI();

    const btnTriggerSign = document.getElementById("btn-trigger-consent-sign");
    expect(btnTriggerSign.disabled).toBe(false);
    btnTriggerSign.click();

    await vi.waitFor(() => {
      expect(document.getElementById("portal-sign-modal")).not.toBeNull();
      expect(document.getElementById("sig-password")).not.toBeNull();
    });
    expect(document.getElementById("sign-username")).toBeNull();

    const passwordInput = document.getElementById("sig-password");
    passwordInput.value = "my-secret-pin-4444";
    passwordInput.dispatchEvent(new Event("input", { bubbles: true }));

    // Trigger verify signature submit
    await portal.verifyAndSubmitSignature({
      username: "subject_001",
      password: "my-secret-pin-4444", // pragma: allowlist secret
      meaningCode: "Enrollment Confirmation and Consent",
    });

    // Password must be instantly cleaned
    expect(passwordInput.value).toBe("");
    expect(portal.state.consentSigned).toBe(true);
  });

  it("verifies credential hygiene on cancel or failure", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();

    portal.state.consentPassed = true;
    portal.state.livenessVerified = true;
    portal.state.consentLivenessToken = "mock-token-123";
    await portal.loadConsentDetails();
    portal.renderConsentUI();

    const btnTriggerSign = document.getElementById("btn-trigger-consent-sign");
    btnTriggerSign.click();

    await vi.waitFor(() => {
      expect(document.getElementById("sig-password")).not.toBeNull();
    });

    const passwordInput = document.getElementById("sig-password");
    passwordInput.value = "dont-leak-me";
    passwordInput.dispatchEvent(new Event("input", { bubbles: true }));

    // Cancel modal
    portal.closeSignatureModal();

    expect(passwordInput.value).toBe("");
  });

  it("asserts accessibility attributes on the new consent review section and signing modal", async () => {
    const portal = await import("../src/index.js");
    portal.openSignatureModal("consent");
    await vi.waitFor(() => {
      expect(document.getElementById("portal-sign-modal")).not.toBeNull();
    });
    const modal = document.getElementById("portal-sign-modal");
    expect(modal.getAttribute("role")).toBe("dialog");
    expect(modal.getAttribute("aria-modal")).toBe("true");
    expect(modal.getAttribute("aria-labelledby")).toBeTruthy();

    const compBanner = document.getElementById("comprehension-status-banner");
    expect(compBanner.getAttribute("role")).toBe("status");
    expect(compBanner.getAttribute("aria-live")).toBe("polite");
    portal.closeSignatureModal();
  });

  it("posts ADR-2259 step-up verification and CaptureConsentRequest fields when authenticated, and focuses #sign-password on error", async () => {
    const portal = await import("../src/index.js");
    await portal.initializeApp();

    portal.state.session.userId = "subject_001";
    portal.state.session.token = "live-session-jwt"; // pragma: allowlist secret
    portal.state.session.isOfflineMode = false;
    portal.state.session.isDemoMode = false;
    portal.state.consentPassed = true;
    portal.state.livenessVerified = true;
    portal.state.consentLivenessToken = "live-liveness-token-001";
    portal.state.consentContent = {
      template_id: "template-icf",
      template_name: "Main Informed Consent Form",
      study_id: "study_01",
      site_id: "site_alpha",
      protocol_version: "v1.0",
      language_code: "en",
      version_index: 1,
      clauses: [],
    };
    portal.renderConsentUI();
    await Promise.resolve();

    const calls = [];
    let failStepUp = true;
    globalThis.fetch = vi.fn().mockImplementation(async (url, opts) => {
      calls.push({ url: String(url), opts });
      if (
        String(url).includes("/api/v1/participant/auth/signature-verification")
      ) {
        if (failStepUp) {
          return {
            ok: false,
            status: 401,
            json: async () => ({ detail: "INVALID_CREDENTIALS" }),
          };
        }
        return {
          ok: true,
          json: async () => ({ sig_token: "sig-token-live-1", expires_in: 60 }),
        };
      }
      if (
        String(url).includes("/api/v1/participant/studies/study_01/consent")
      ) {
        return {
          ok: true,
          json: async () => ({
            id: "consent-1",
            status: "ACTIVE",
            consent_revision: "v1.0",
            signed_at_utc: "2026-12-09T20:00:00Z",
          }),
        };
      }
      return { ok: true, json: async () => ({}) };
    });

    document.getElementById("btn-trigger-consent-sign").click();
    await vi.waitFor(() => {
      expect(document.getElementById("sig-password")).not.toBeNull();
    });
    const passwordInput = document.getElementById("sig-password");
    passwordInput.value = "wrong-pin"; // pragma: allowlist secret

    // Failed step-up wipes password, keeps modal open, displays error, and focuses #sig-password
    await portal.verifyAndSubmitSignature({
      username: "subject_001",
      password: "wrong-pin", // pragma: allowlist secret
      meaningCode: "Enrollment Confirmation and Consent",
    });
    expect(passwordInput.value).toBe("");
    expect(portal.state.consentSigned).toBe(false);
    expect(document.activeElement?.id).toBe("sig-password");
    expect(portal.state.modalError).toContain(
      "Signature Verification Rejected"
    );

    // Retry with valid credentials sends participant-edge capture request
    failStepUp = false;
    calls.length = 0;
    passwordInput.value = "correct-pin"; // pragma: allowlist secret
    await portal.verifyAndSubmitSignature({
      username: "subject_001",
      password: "correct-pin", // pragma: allowlist secret
      meaningCode: "Enrollment Confirmation and Consent",
    });

    expect(
      calls.some(
        (c) =>
          c.url.includes("/api/v1/econsent/") || c.url.includes("/api/v1/ai/")
      )
    ).toBe(false);

    const stepUpCall = calls.find((c) =>
      c.url.includes("/api/v1/participant/auth/signature-verification")
    );
    expect(stepUpCall).toBeDefined();
    expect(JSON.parse(stepUpCall.opts.body)).toEqual({
      username: "subject_001",
      password: "correct-pin", // pragma: allowlist secret
      action: "/api/v1/participant/studies/study_01/consent",
      semantic_action: "beacon.consent.capture",
    });

    const captureCall = calls.find(
      (c) =>
        c.url.includes("/api/v1/participant/studies/study_01/consent") &&
        c.opts?.method === "POST"
    );
    expect(captureCall).toBeDefined();
    expect(captureCall.opts.headers["X-Sig-Token"]).toBe("sig-token-live-1");
    const captureBody = JSON.parse(captureCall.opts.body);
    expect(captureBody).toMatchObject({
      study_key: "study_01",
      site_key: "site_alpha",
      participant_key: "subject_001",
      template_code: "template-icf",
      consent_revision: "v1.0",
      locale: "en",
      signing_intent: "Enrollment Confirmation and Consent",
      liveness_attestation_token: "live-liveness-token-001",
    });
    expect(captureBody.document_digest_sha256).toMatch(/^[0-9a-f]{64}$/);
    expect(portal.state.consentSigned).toBe(true);
    expect(portal.state.consentSignedReceipt).toMatchObject({
      templateTitle: "Main Informed Consent Form",
      revision: "v1.0",
      locale: "en",
    });
    expect(portal.state.consentSignedReceipt.timeZone).toBeTruthy();
  });

  it("hydrates canonical tenant/study/site GUIDs from /api/v1/participant/context and never falls back to DEFAULT_FALLBACK_UUID", async () => {
    const portal = await import("../src/index.js");
    const consentEdge = await import("../src/features/consent-edge.js");
    const auth = await import("../src/features/auth.js");
    await portal.initializeApp();

    const tenantGuid = "aaaaaaaa-1111-4111-8111-111111111111";
    const studyGuid = "bbbbbbbb-2222-4222-8222-222222222222";
    const siteGuid = "cccccccc-3333-4333-8333-333333333333";
    const participantGuid = "dddddddd-4444-4444-8444-444444444444";

    // 1. Claims hydration populates tenantId and logout clears it
    const claimsResult = auth.hydrateSessionScopeFromClaims({
      tenant_id: tenantGuid,
      assigned_studies: [studyGuid],
      site_ids: [siteGuid],
    });
    expect(claimsResult).toEqual({
      tenantId: tenantGuid,
      studyId: studyGuid,
      siteId: siteGuid,
    });
    expect(portal.state.session.tenantId).toBe(tenantGuid);

    // 2. When live session lacks study/site/tenant, ensureLiveParticipantScope hydrates from /api/v1/participant/context
    portal.state.session.isDemoMode = false;
    portal.state.session.userId = participantGuid;
    portal.state.session.tenantId = null;
    portal.state.session.studyId = null;
    portal.state.session.siteId = null;
    portal.state.consentContent = null;

    const apiCalls = [];
    const mockDispatch = vi.fn(async (endpoint) => {
      apiCalls.push(endpoint);
      if (endpoint === "api/v1/participant/context") {
        return {
          tenant_id: tenantGuid,
          participant_id: participantGuid,
          assigned_studies: [studyGuid],
          assigned_sites: [siteGuid],
        };
      }
      return {};
    });

    const hydratedScope = await consentEdge.ensureLiveParticipantScope(
      mockDispatch,
      { requireSite: true }
    );
    expect(apiCalls).toEqual(["api/v1/participant/context"]);
    expect(hydratedScope.ok).toBe(true);
    expect(hydratedScope.tenantKey).toBe(tenantGuid);
    expect(hydratedScope.studyKey).toBe(studyGuid);
    expect(hydratedScope.siteKey).toBe(siteGuid);
    expect(hydratedScope.participantKey).toBe(participantGuid);
    expect(portal.state.session.tenantId).toBe(tenantGuid);
    expect(portal.state.session.studyId).toBe(studyGuid);
    expect(portal.state.session.siteId).toBe(siteGuid);

    // 3. If /context cannot supply missing scope, fails fast with guidance and never fabricates 00000000-...-000000000001
    portal.state.session.tenantId = null;
    portal.state.session.studyId = null;
    portal.state.session.siteId = null;
    const emptyDispatch = vi.fn(async () => ({
      assigned_studies: [],
      assigned_sites: [],
    }));
    const missingScope = await consentEdge.ensureLiveParticipantScope(
      emptyDispatch,
      { requireSite: true }
    );
    expect(missingScope.ok).toBe(false);
    expect(missingScope.studyKey).toBeNull();
    expect(missingScope.siteKey).toBeNull();
    expect(missingScope.tenantKey).toBeNull();
    expect(missingScope.message).toContain("Study scope is incomplete");
    expect(JSON.stringify(missingScope)).not.toContain(
      "00000000-0000-0000-0000-000000000001"
    );

    // 4. normalizeParticipantTemplateResponse hydrates canonical scope GUIDs from server template
    const normalized = consentEdge.normalizeParticipantTemplateResponse({
      template_code: "ICF-MAIN",
      tenant_id: tenantGuid,
      study_id: studyGuid,
      site_id: siteGuid,
      clauses: [],
      comprehension_questions: [],
    });
    expect(normalized.consentContent.tenant_id).toBe(tenantGuid);
    expect(normalized.consentContent.study_id).toBe(studyGuid);
    expect(normalized.consentContent.site_id).toBe(siteGuid);
    expect(portal.state.session.tenantId).toBe(tenantGuid);
    expect(portal.state.session.studyId).toBe(studyGuid);
    expect(portal.state.session.siteId).toBe(siteGuid);
  });
});
