import "fake-indexeddb/auto";
import { createApp } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import PinSetupModal from "../src/components/PinSetupModal.vue";
import { submitDemoConsentSignature } from "../src/features/consent-online-signing.js";
import { queueOfflineEproSubmission } from "../src/features/epro-offline-queue.js";
import { finalizeConfirmedOnlineEpro } from "../src/features/epro-online-signing.js";
import { logAuditRecord, renderLedger } from "../src/features/audit.js";
import { signIn } from "../src/features/auth.js";
import {
  MIN_PIN_LENGTH,
  PORTAL_IDLE_LOCK_MS,
  allowStorageMockAuth,
  checkPINWrapper,
  confirmPINReset,
  destroyParticipantDatabase,
  flushActiveQuestionnaireDraft,
  handlePINSetupSubmit,
  handlePINUnlockSubmit,
  handlePortalIdleLock,
  hasVerifiedParticipantIdentity,
  login,
  logout,
  resetAllParticipantStores,
  startPortalIdleLock,
  state,
} from "../src/index.js";
import { pinia } from "../src/stores/pinia.js";
import { useAuditStore } from "../src/stores/audit.js";
import { useComplianceStore } from "../src/stores/compliance.js";
import { useConsentStore } from "../src/stores/consent.js";
import { useInboxStore } from "../src/stores/inbox.js";
import { useSessionStore } from "../src/stores/session.js";
import { useSyncStore } from "../src/stores/sync.js";
import { useTasksStore } from "../src/stores/tasks.js";
import { useUiStore } from "../src/stores/ui.js";
import { useWalletStore } from "../src/stores/wallet.js";
import {
  clearInMemoryKey,
  clearPinLockoutState,
  closeAllDatabases,
  getAssignmentsFromDB,
  getDraft,
  getInMemorySessionKey,
  getInstrumentFromDB,
  getInstrumentsFromDB,
  getPinLockoutState,
  initSessionKey,
  openDatabase,
  saveAssignmentsToDB,
  saveInstrumentsToDB,
  setActiveUserId,
} from "../src/sync-queue.js";

async function readAllRawRecords(storeName, userId) {
  const db = await openDatabase(userId);
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readonly");
    const req = tx.objectStore(storeName).getAll();
    req.onsuccess = () => resolve(req.result || []);
    req.onerror = () => reject(req.error);
  });
}

describe("Unified Participant Session Security Boundary & Encrypted Offline Vault", () => {
  beforeEach(async () => {
    vi.useRealTimers();
    localStorage.clear();
    sessionStorage.clear();
    clearInMemoryKey();
    closeAllDatabases();
    setActiveUserId(null);
    resetAllParticipantStores({ preserveDemoDefaults: false });
    document.body.innerHTML = `
      <div id="portal-ledger-timeline"></div>
      <div id="tasks-list-container"></div>
      <div id="questionnaire-form-error" style="display:none"></div>
      <input id="setup-pin" type="password" />
      <input id="confirm-setup-pin" type="password" />
      <input id="unlock-pin" type="password" />
    `;
    window.__MOCK_TEST_ENV__ = true;
  });

  afterEach(() => {
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  describe("1. Compile-time production mock-auth gate", () => {
    it("evaluates allowStorageMockAuth to false in production and true in demo/test", () => {
      expect(allowStorageMockAuth({ PROD: true, MODE: "production" })).toBe(
        false
      );
      expect(allowStorageMockAuth({ PROD: true, MODE: "demo" })).toBe(true);
      expect(
        allowStorageMockAuth({
          PROD: true,
          MODE: "production",
          VITE_DEMO_MODE: "true",
        })
      ).toBe(true);
      expect(allowStorageMockAuth({ PROD: false, MODE: "test" })).toBe(true);
    });

    it("rejects storage mock_token and mock_user_id when import.meta.env.PROD is true", async () => {
      vi.stubEnv("PROD", true);
      vi.stubEnv("MODE", "production");
      window.__MOCK_TEST_ENV__ = false;

      sessionStorage.setItem("mock_user_id", "subject_bypass_99");
      sessionStorage.setItem("mock_token", "synthetic_mock_jwt_99"); // pragma: allowlist secret
      localStorage.setItem("mock_user_id", "subject_bypass_99");
      localStorage.setItem("mock_token", "synthetic_mock_jwt_99"); // pragma: allowlist secret

      window.Keycloak = class StubUnauthKeycloak {
        async init() {
          this.authenticated = false;
          this.token = null;
          return false;
        }
        async login() {}
      };

      await signIn();
      expect(state.session.token).toBeNull();
      expect(state.session.userId).toBeNull();

      state.session.userId = "subject_bypass_99";
      expect(hasVerifiedParticipantIdentity()).toBe(false);

      await login();
      expect(state.session.token).toBeNull();

      delete window.Keycloak;
      window.__MOCK_TEST_ENV__ = true;
    });
  });

  describe("2. Centralized Pinia store reset registry, blob URL revocation & logout DB destruction", () => {
    it("resets all 9 Pinia stores, revokes blob URLs, empties ledger DOM, and destroys IndexedDB on logout", async () => {
      const userId = "subj_shared_tablet_01";
      await initSessionKey("tablet-session-secret", userId);
      state.session.userId = userId;
      state.session.token = "live_oidc_token_01"; // pragma: allowlist secret
      state.session.studyId = "STUDY-99";
      state.session.siteId = "SITE-01";
      state.session.isDemoMode = false;

      const walletStore = useWalletStore(pinia);
      const consentStore = useConsentStore(pinia);
      const auditStore = useAuditStore(pinia);
      const tasksStore = useTasksStore(pinia);
      const complianceStore = useComplianceStore(pinia);
      const inboxStore = useInboxStore(pinia);
      const syncStore = useSyncStore(pinia);
      const uiStore = useUiStore(pinia);
      const sessionStore = useSessionStore(pinia);

      walletStore.walletBalance = 240.5;
      walletStore.achAccountMask = "ACH-***9999";
      walletStore.expenseOcr.previewUrl = "blob:https://portal.test/receipt-1";
      consentStore.consentSigned = true;
      consentStore.consentLivenessToken = "live_tok_123"; // pragma: allowlist secret
      tasksStore.assignments = [
        { id: "a_phi_1", instrument_id: "i_1", status: "PENDING" },
      ];
      complianceStore.compliance = { adherence: 98 };
      inboxStore.notifications = [{ id: "n_1", title: "Private reminder" }];
      syncStore.submissions = [{ sequence_number: 1, status: "SYNCED" }];
      uiStore.peekRecord = { type: "ledger", title: "Sensitive peek" };
      state.customFallbackKey = "stale_value";

      await logAuditRecord("GENESIS", { study: "STUDY-99" }, "Booted");
      expect(auditStore.ledgerBlocks.length).toBe(1);
      expect(
        document.getElementById("portal-ledger-timeline").textContent
      ).toContain("Study portal opened");

      await saveAssignmentsToDB(tasksStore.assignments);
      const revokeSpy = vi
        .spyOn(URL, "revokeObjectURL")
        .mockImplementation(() => {});
      const deleteDbSpy = vi.spyOn(indexedDB, "deleteDatabase");

      await logout({ confirmed: true });

      expect(revokeSpy).toHaveBeenCalledWith(
        "blob:https://portal.test/receipt-1"
      );
      expect(walletStore.walletBalance).toBeNull();
      expect(walletStore.achAccountMask).toBeNull();
      expect(walletStore.expenseOcr.previewUrl).toBeNull();
      expect(consentStore.consentSigned).toBe(false);
      expect(consentStore.consentLivenessToken).toBeNull();
      expect(auditStore.ledgerBlocks).toEqual([]);
      expect(tasksStore.assignments).toEqual([]);
      expect(complianceStore.compliance).toBeNull();
      expect(inboxStore.notifications).toEqual([]);
      expect(syncStore.submissions).toEqual([]);
      expect(uiStore.peekRecord).toBeNull();
      expect(sessionStore.session.userId).toBeNull();
      expect(sessionStore.session.token).toBeNull();
      expect(state.customFallbackKey).toBeUndefined();
      expect(getInMemorySessionKey()).toBeNull();
      expect(
        document
          .getElementById("portal-ledger-timeline")
          .querySelector('[data-ledger-empty="true"]')
      ).not.toBeNull();
      expect(deleteDbSpy).toHaveBeenCalledWith(`SubjectPortalSyncDB_${userId}`);
    });

    it("destroyParticipantDatabase clears locked data and deletes the per-user DB", async () => {
      const userId = "subj_destroy_02";
      await initSessionKey("destroy-secret", userId);
      await saveAssignmentsToDB([{ id: "a_destroy", title: "PHI Survey" }]);
      const deleted = await destroyParticipantDatabase(userId);
      expect(deleted).toBe(true);
      expect(getInMemorySessionKey()).toBeNull();
    });
  });

  describe("3. Encrypted offline vault (assignments & instruments) & fail-closed behavior", () => {
    it("fails closed when locked, stores AES-256-GCM ciphertext envelopes, and hydrates after PIN unlock", async () => {
      const userId = "subj_vault_01";
      setActiveUserId(userId);
      state.session.userId = userId;
      state.session.token = "oidc_vault_token"; // pragma: allowlist secret

      // Locked: must fail closed
      clearInMemoryKey();
      expect(
        await saveAssignmentsToDB([
          { id: "assign_phi", instrument_name: "Oncology Pain Scale" },
        ])
      ).toBe(false);
      expect(
        await saveInstrumentsToDB([
          {
            id: "inst_phi",
            name: "Oncology Pain Scale",
            items: { q1: { label: "Describe tumor pain" } },
          },
        ])
      ).toBe(false);
      expect(await getAssignmentsFromDB()).toEqual([]);
      expect(await getInstrumentsFromDB()).toEqual([]);
      expect(await getInstrumentFromDB("inst_phi")).toBeNull();

      // Configure 6-digit PIN and store encrypted records
      state.pinSetup.pin = "246810";
      state.pinSetup.confirmPin = "246810";
      await handlePINSetupSubmit();
      expect(getInMemorySessionKey()).not.toBeNull();

      expect(
        await saveAssignmentsToDB([
          {
            id: "assign_phi",
            instrument_id: "inst_phi",
            instrument_name: "Oncology Pain Scale",
            status: "PENDING",
          },
        ])
      ).toBe(true);
      expect(
        await saveInstrumentsToDB([
          {
            id: "inst_phi",
            name: "Oncology Pain Scale",
            items: { q1: { label: "Describe tumor pain" } },
          },
        ])
      ).toBe(true);

      // Inspect raw IndexedDB records: zero plaintext PHI/titles/questions
      const rawAssignments = await readAllRawRecords("assignments", userId);
      const rawInstruments = await readAllRawRecords("instruments", userId);
      expect(rawAssignments.length).toBe(1);
      expect(rawAssignments[0].encrypted).toBe(true);
      expect(typeof rawAssignments[0].payload).toBe("string");
      expect(JSON.stringify(rawAssignments)).not.toContain(
        "Oncology Pain Scale"
      );

      expect(rawInstruments.length).toBe(1);
      expect(rawInstruments[0].encrypted).toBe(true);
      expect(typeof rawInstruments[0].payload).toBe("string");
      expect(JSON.stringify(rawInstruments)).not.toContain(
        "Describe tumor pain"
      );

      // Simulate reload (clear memory + clear reactive state), then unlock with PIN
      clearInMemoryKey();
      state.assignments = [];
      state.instruments = {};
      expect(await getAssignmentsFromDB()).toEqual([]);

      state.pinUnlock.pin = "246810";
      await handlePINUnlockSubmit();

      expect(state.assignments.length).toBe(1);
      expect(state.assignments[0].instrument_name).toBe("Oncology Pain Scale");
      expect(state.instruments.inst_phi?.name).toBe("Oncology Pain Scale");
    });
  });

  describe("4. Ledger PHI minimization (EPRO_SUBMIT & SIGN_CONSENT)", () => {
    it("stores answers_sha256 and answer_count instead of raw answers in EPRO_SUBMIT and masks subject_pseudonym in SIGN_CONSENT", async () => {
      const userId = "alice.patient@example.org";
      await initSessionKey("ledger-min-secret", userId);
      state.session.userId = userId;
      state.session.token = "oidc_tok_ledger"; // pragma: allowlist secret
      state.assignments = [
        { id: "assign_min_1", instrument_id: "inst_min_1", status: "PENDING" },
      ];

      const active = {
        assignment: state.assignments[0],
        instrument: { id: "inst_min_1", name: "Daily Diary" },
      };
      const rawAnswers = { pain_score: 7, symptom_note: "Severe migraine" };

      await finalizeConfirmedOnlineEpro({
        active,
        rawAnswers,
        cleanUsername: userId,
        finalReason: "Initial Questionnaire Completion",
        deviceTimestampUtc: "2026-12-17T12:00:00Z",
        recordId: "rec_123",
        deps: {
          dispatchApi: vi.fn().mockResolvedValue({}),
          isAuthenticatedSession: () => false,
          logAuditRecord,
          renderCompliance: vi.fn(),
          renderTasks: vi.fn(),
          showView: vi.fn(),
        },
      });

      await queueOfflineEproSubmission({
        active,
        rawAnswers,
        cleanUsername: userId,
        finalReason: "Offline Completion",
        toastMessage: "Queued",
        attemptImmediateSync: false,
        deps: {
          isAuthenticatedSession: () => false,
          logAuditRecord,
          renderCompliance: vi.fn(),
          renderTasks: vi.fn(),
          showView: vi.fn(),
          syncOfflineQueue: vi.fn(),
        },
      });

      await submitDemoConsentSignature({
        cleanUsername: userId,
        finalReason: "Enrollment Confirmation",
        meta: {
          tpl: { template_name: "ICF" },
          templateCode: "ICF-MAIN",
          versionIndex: 1,
          consentRevision: "v1.0",
          locale: "en",
        },
        onSuccessClose: vi.fn(),
        deps: {
          logAuditRecord,
          loadConsentDetails: vi.fn(),
        },
      });

      const eproBlocks = state.ledgerBlocks.filter(
        (b) => b.action === "EPRO_SUBMIT"
      );
      expect(eproBlocks.length).toBe(2);
      for (const block of eproBlocks) {
        expect(block.details.answers).toBeUndefined();
        expect(block.details.answer_count).toBe(2);
        expect(block.details.answers_sha256).toMatch(/^[a-f0-9]{64}$/i);
        expect(JSON.stringify(block)).not.toContain("Severe migraine");
      }

      const consentBlock = state.ledgerBlocks.find(
        (b) => b.action === "SIGN_CONSENT"
      );
      expect(consentBlock).toBeDefined();
      expect(consentBlock.details.subject_pseudonym).not.toBe(userId);
      expect(consentBlock.details.subject_pseudonym).toContain("***");
    });
  });

  describe("5. 6-digit PIN policy, WCAG PinSetupModal, and reload-persistent lockout", () => {
    it("enforces MIN_PIN_LENGTH = 6 in PinSetupModal and handlePINSetupSubmit", async () => {
      expect(MIN_PIN_LENGTH).toBe(6);
      state.pinSetup.isOpen = true;
      const host = document.createElement("div");
      document.body.appendChild(host);
      const app = createApp(PinSetupModal);
      app.use(pinia);
      app.mount(host);

      const input = host.querySelector("#setup-pin");
      expect(input.getAttribute("minlength")).toBe("6");
      expect(input.getAttribute("aria-describedby")).toContain(
        "setup-pin-hint"
      );
      expect(host.querySelector("#setup-pin-hint").textContent).toContain(
        "6 numeric"
      );

      state.pinSetup.pin = "12345";
      state.pinSetup.confirmPin = "12345";
      await handlePINSetupSubmit();
      expect(state.pinSetup.error).toContain("at least 6 numeric digits");
      expect(getInMemorySessionKey()).toBeNull();

      app.unmount();
      host.remove();
    });

    it("persists 5-attempt lockout in IndexedDB across reload and clears only after OIDC-verified PIN reset", async () => {
      const userId = "subj_lockout_01";
      setActiveUserId(userId);
      state.session.userId = userId;
      state.session.token = "oidc_lockout_tok"; // pragma: allowlist secret

      state.pinSetup.pin = "654321";
      state.pinSetup.confirmPin = "654321";
      await handlePINSetupSubmit();
      clearInMemoryKey();

      for (let i = 0; i < 5; i++) {
        state.pinUnlock.pin = "000000";
        await handlePINUnlockSubmit();
      }
      expect(state.pinUnlock.isLockedOut).toBe(true);
      expect(state.pinUnlock.failedAttempts).toBe(5);

      const persisted = await getPinLockoutState(userId);
      expect(persisted.isLockedOut).toBe(true);
      expect(persisted.failedAttempts).toBe(5);
      expect(persisted.lockedAt).toBeTruthy();

      // Simulate full page reload: clear volatile reactive state
      state.pinUnlock.failedAttempts = 0;
      state.pinUnlock.isLockedOut = false;
      state.pinUnlock.error = "";
      state.pinUnlock.isOpen = false;

      await checkPINWrapper();
      expect(state.pinUnlock.isOpen).toBe(true);
      expect(state.pinUnlock.isLockedOut).toBe(true);
      expect(state.pinUnlock.failedAttempts).toBe(5);

      // OIDC-verified PIN reset clears lockout state
      await confirmPINReset();
      const afterReset = await getPinLockoutState(userId);
      expect(afterReset.isLockedOut).toBe(false);
      expect(afterReset.failedAttempts).toBe(0);
      await clearPinLockoutState(userId);
    });
  });

  describe("6. 15-minute wall-clock idle auto-lock (BEAC-NFR-702)", () => {
    it("flushes active questionnaire draft before zeroizing session key and opens PinUnlockModal after 15 minutes or sleep wake", async () => {
      let clockMs = 1_700_000_000_000;
      const now = () => clockMs;

      const userId = "subj_idle_01";
      setActiveUserId(userId);
      state.session.userId = userId;
      state.session.token = "oidc_idle_tok"; // pragma: allowlist secret
      state.session.isDemoMode = false;

      state.pinSetup.pin = "135790";
      state.pinSetup.confirmPin = "135790";
      await handlePINSetupSubmit();
      expect(getInMemorySessionKey()).not.toBeNull();

      state.assignments = [
        { id: "assign_idle_1", instrument_id: "inst_1", status: "PENDING" },
      ];
      state.activeQuestionnaire = {
        assignment: state.assignments[0],
        instrument: { id: "inst_1", items: { q1: { type: "text" } } },
        answers: { q1: "Feeling better today" },
      };

      const controller = startPortalIdleLock({
        timeoutMs: PORTAL_IDLE_LOCK_MS,
        isSessionActive: () => Boolean(state.session.userId),
        onIdleLock: handlePortalIdleLock,
        now,
      });

      // Activity at 10 minutes resets idle timer (no lock yet)
      clockMs += 10 * 60 * 1000;
      window.dispatchEvent(new Event("pointerdown"));
      expect(await controller.checkNow()).toBe(false);
      expect(getInMemorySessionKey()).not.toBeNull();

      // Wall-clock jump (tablet sleep 16 min) + visibilitychange wake triggers immediate lock
      clockMs += 16 * 60 * 1000;
      Object.defineProperty(document, "visibilityState", {
        configurable: true,
        value: "visible",
      });
      document.dispatchEvent(new Event("visibilitychange"));
      // Wait for async draft flush + key zeroization + checkPINWrapper
      await vi.waitFor(() => {
        expect(getInMemorySessionKey()).toBeNull();
        expect(state.pinUnlock.isOpen).toBe(true);
      });

      // Re-unlock with PIN and verify the draft was flushed BEFORE key zeroization!
      state.pinUnlock.pin = "135790";
      await handlePINUnlockSubmit();
      const savedDraft = await getDraft("assign_idle_1");
      expect(savedDraft).toEqual({ q1: "Feeling better today" });

      controller.stop();
    });

    it("expires portal session on idle lock when no PIN wrapper is configured", async () => {
      const userId = "subj_idle_nopin";
      setActiveUserId(userId);
      state.session.userId = userId;
      state.session.token = "oidc_nopin_tok"; // pragma: allowlist secret

      await handlePortalIdleLock();
      expect(state.session.token).toBeNull();
      expect(state.session.sessionExpired).toBe(true);
      expect(state.authError).toContain("15 minutes of inactivity");
    });
  });

  describe("7. Atomic questionnaire draft-flush ordering", () => {
    it("preserves state.activeQuestionnaire and shows failure alert when draft persistence fails", async () => {
      const userId = "subj_atomic_01";
      setActiveUserId(userId);
      state.session.userId = userId;
      clearInMemoryKey(); // Locked key causes saveDraft() to fail closed (return false)

      state.assignments = [
        { id: "assign_atomic_1", instrument_id: "inst_1", status: "PENDING" },
      ];
      state.activeQuestionnaire = {
        assignment: state.assignments[0],
        instrument: { id: "inst_1", items: { q1: { type: "text" } } },
        answers: { q1: "Critical clinical symptom" },
      };

      const saved = await flushActiveQuestionnaireDraft({ clearActive: true });

      expect(saved).toBe(false);
      expect(state.activeQuestionnaire).not.toBeNull();
      expect(state.activeQuestionnaire.answers).toEqual({
        q1: "Critical clinical symptom",
      });
      const banner = document.getElementById("questionnaire-form-error");
      expect(banner.style.display).toBe("block");
      expect(banner.textContent).toContain("Your answers remain open");
    });
  });
});
