// CAD-3319: what the portal leaves on the device, who may open it, and what a lock hides.
import "fake-indexeddb/auto";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { login, signIn } from "../src/features/auth.js";
import { verifyOfflinePinCredential } from "../src/features/epro-offline-queue.js";
import {
  cancelPINReset,
  checkPINWrapper,
  handlePINSetupSubmit,
  handlePINUnlockSubmit,
  handlePortalIdleLock,
  initializeApp,
  logout,
  PENDING_OIDC_PIN_RESET_KEY,
  resetAllParticipantStores,
  state,
  unmountApp,
} from "../src/index.js";
import { verifyAndSubmitSignature } from "../src/features/signature.js";
import { resetPortalRouterForTests } from "../src/router/index.js";
import {
  bulkUpdateSubmissionStatuses,
  clearInMemoryKey,
  closeAllDatabases,
  destroyParticipantDatabase,
  getAllSubmissions,
  getDraft,
  getInMemorySessionKey,
  getPinLockoutState,
  initSessionKey,
  openDatabase,
  queueSubmission,
  saveDraft,
  setActiveUserId,
  updateSubmissionStatus,
} from "../src/sync-queue.js";

const PARTICIPANT = "subj_vault_01";
const OTHER_PARTICIPANT = "subj_vault_02";
const PIN = "246810";
const WRONG_PIN = "111111";
const FREE_TEXT = "Dizzy after the evening dose";

const EXPENSE_KEY = "cadence.wallet.expenseIdempotency";
const DISBURSE_KEY = "cadence.wallet.disburseIdempotency";

function actAs(userId, { token = `oidc_${userId}`, offline = false } = {}) {
  setActiveUserId(userId);
  state.session.userId = userId;
  state.session.token = token;
  state.session.isOfflineMode = offline;
  state.session.isDemoMode = false;
}

async function setUpPin(userId = PARTICIPANT, pin = PIN) {
  actAs(userId);
  state.pinSetup.pin = pin;
  state.pinSetup.confirmPin = pin;
  await handlePINSetupSubmit();
  expect(getInMemorySessionKey()).not.toBeNull();
}

function queueDiary(overrides = {}) {
  return queueSubmission({
    subject_id: PARTICIPANT,
    diary_id: "inst_daily_diary",
    assignment_id: "assign_01",
    answers: { vssbp: 121, symptom_note: FREE_TEXT },
    change_reason: `Signed late because: ${FREE_TEXT}`,
    username: PARTICIPANT,
    ...overrides,
  });
}

/** Reads the store the way someone holding the device would, past the portal's own code. */
async function readRawSubmissions(userId = PARTICIPANT) {
  const db = await openDatabase(userId);
  return new Promise((resolve, reject) => {
    const req = db
      .transaction("submissions", "readonly")
      .objectStore("submissions")
      .getAll();
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

async function writeRawSubmission(record, userId = PARTICIPANT) {
  const db = await openDatabase(userId);
  await new Promise((resolve, reject) => {
    const tx = db.transaction("submissions", "readwrite");
    tx.objectStore("submissions").put(record);
    tx.oncomplete = resolve;
    tx.onerror = () => reject(tx.error);
  });
}

async function enterWrongPins(count) {
  for (let i = 0; i < count; i++) {
    state.pinUnlock.pin = WRONG_PIN;
    await handlePINUnlockSubmit();
  }
}

/** What a reload leaves: nothing in memory, everything in IndexedDB. */
function reloadPage() {
  clearInMemoryKey();
  closeAllDatabases();
  resetAllParticipantStores({ preserveDemoDefaults: false });
}

describe("Offline vault, PIN lockout and idle lock (CAD-3319)", () => {
  beforeEach(async () => {
    vi.useRealTimers();
    window.__MOCK_TEST_ENV__ = true;
    resetPortalRouterForTests();
    localStorage.clear();
    sessionStorage.clear();
    reloadPage();
    for (const userId of [PARTICIPANT, OTHER_PARTICIPANT]) {
      await destroyParticipantDatabase(userId);
    }
    setActiveUserId(null);
    document.body.innerHTML = `<div id="app"></div>`;
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: false,
      status: 503,
      json: async () => ({}),
    });
  });

  afterEach(() => {
    unmountApp();
    window.history.replaceState(null, "", "/");
    window.__MOCK_TEST_ENV__ = true;
    delete window.Keycloak;
    delete window.keycloakInstance;
    vi.restoreAllMocks();
    document.body.innerHTML = "";
  });

  describe("answers at rest (ADR-2360, BEAC-NFR-714)", () => {
    beforeEach(async () => {
      actAs(PARTICIPANT);
      await initSessionKey("vault-at-rest-seed", PARTICIPANT);
    });

    it.each([
      [
        "updateSubmissionStatus",
        (seq, resolved_answers) =>
          updateSubmissionStatus(seq, "MERGED", { resolved_answers }),
      ],
      [
        "bulkUpdateSubmissionStatuses",
        (seq, resolved_answers) =>
          bulkUpdateSubmissionStatuses([
            {
              sequence_number: seq,
              status: "MERGED",
              additionalFields: { resolved_answers },
            },
          ]),
      ],
    ])(
      "%s encrypts the answers the server resolved and still reads them back",
      async (_name, applyUpdate) => {
        const { sequence_number: seq } = await queueDiary();
        const resolved = { vssbp: 124, symptom_note: FREE_TEXT };
        await applyUpdate(seq, resolved);

        const [raw] = await readRawSubmissions();
        expect(raw.status).toBe("MERGED");
        expect(JSON.stringify(raw)).not.toContain(FREE_TEXT);
        expect(typeof raw.resolved_answers).toBe("string");

        const [fromCache] = await getAllSubmissions();
        expect(fromCache.resolved_answers).toEqual(resolved);

        // The same key after a reload decrypts it from disk.
        clearInMemoryKey();
        closeAllDatabases();
        await initSessionKey("vault-at-rest-seed", PARTICIPANT);
        const [fromDisk] = await getAllSubmissions();
        expect(fromDisk).toMatchObject({
          status: "MERGED",
          resolved_answers: resolved,
          answers: { vssbp: 121, symptom_note: FREE_TEXT },
          change_reason: `Signed late because: ${FREE_TEXT}`,
        });
      }
    );

    it("encrypts the signing reason, which can hold the participant's own words", async () => {
      await queueDiary();
      expect(JSON.stringify(await readRawSubmissions())).not.toContain(
        FREE_TEXT
      );
    });

    it("leaves resolved answers out instead of writing them in the clear when the vault is locked", async () => {
      const { sequence_number: seq } = await queueDiary();
      clearInMemoryKey();
      const locked = await updateSubmissionStatus(seq, "MERGED", {
        resolved_answers: { symptom_note: FREE_TEXT },
      });

      expect(locked.locked).toBe(true);
      expect(JSON.stringify(await readRawSubmissions())).not.toContain(
        FREE_TEXT
      );
    });

    it("shows no resolved answers while the vault is locked", async () => {
      const { sequence_number: seq } = await queueDiary();
      await updateSubmissionStatus(seq, "MERGED", {
        resolved_answers: { symptom_note: FREE_TEXT },
      });
      clearInMemoryKey();

      const [locked] = await getAllSubmissions();
      expect(locked.locked).toBe(true);
      expect(locked).not.toHaveProperty("resolved_answers");
      expect(locked).not.toHaveProperty("answers");
      expect(locked).not.toHaveProperty("change_reason");
    });

    it("removes resolved answers that an earlier build left unencrypted, and keeps the participant's own", async () => {
      await queueDiary();
      const [record] = await readRawSubmissions();
      await writeRawSubmission({
        ...record,
        status: "MERGED",
        resolved_answers: { symptom_note: FREE_TEXT },
        // Earlier builds also stored the signing reason as it was typed.
        change_reason: "Initial Questionnaire Completion",
        change_reason_encrypted: undefined,
      });
      expect(JSON.stringify(await readRawSubmissions())).toContain(FREE_TEXT);

      // The next visit opens the database again, before any PIN is entered.
      reloadPage();
      const [cleaned] = await readRawSubmissions();
      expect(JSON.stringify(cleaned)).not.toContain(FREE_TEXT);
      expect(cleaned.answers).toBe(record.answers);

      actAs(PARTICIPANT);
      await initSessionKey("vault-at-rest-seed", PARTICIPANT);
      const [opened] = await getAllSubmissions();
      expect(opened).toMatchObject({
        status: "MERGED",
        answers: { vssbp: 121, symptom_note: FREE_TEXT },
        change_reason: "Initial Questionnaire Completion",
        resolved_answers: null,
      });
    });

    it("refuses resolved answers that were copied from another submission", async () => {
      const first = await queueDiary();
      const second = await queueDiary({ assignment_id: "assign_02" });
      await updateSubmissionStatus(first.sequence_number, "MERGED", {
        resolved_answers: { vssbp: 199 },
      });
      const raw = await readRawSubmissions();
      await writeRawSubmission({
        ...raw.find((r) => r.sequence_number === second.sequence_number),
        resolved_answers: raw.find(
          (r) => r.sequence_number === first.sequence_number
        ).resolved_answers,
      });

      const tampered = (await getAllSubmissions()).find(
        (r) => r.sequence_number === second.sequence_number
      );
      expect(tampered.status).toBe("DECRYPTION_ERROR");
      expect(tampered).not.toHaveProperty("resolved_answers");
    });
  });

  describe("PIN reset isolation", () => {
    async function leaveAnswersOnDevice() {
      await setUpPin();
      await queueDiary();
      await saveDraft("assign_02", { vssbp: "118" });
    }

    async function expectAnswersIntact() {
      expect(state.pinSetup.isOpen).toBe(false);
      expect(state.pinUnlock.isOpen).toBe(true);
      state.pinUnlock.pin = PIN;
      await handlePINUnlockSubmit();
      const [queued] = await getAllSubmissions();
      expect(queued).toMatchObject({
        status: "QUEUED",
        answers: { vssbp: 121, symptom_note: FREE_TEXT },
      });
      expect(await getDraft("assign_02")).toEqual({ vssbp: "118" });
    }

    it("a leftover reset marker does not erase drafts and queued answers on idle lock", async () => {
      await leaveAnswersOnDevice();
      sessionStorage.setItem(PENDING_OIDC_PIN_RESET_KEY, "true");

      await handlePortalIdleLock();

      expect(sessionStorage.getItem(PENDING_OIDC_PIN_RESET_KEY)).toBeNull();
      await expectAnswersIntact();
    });

    it("a marker left by another participant does not erase this participant's answers", async () => {
      await leaveAnswersOnDevice();
      sessionStorage.setItem(PENDING_OIDC_PIN_RESET_KEY, OTHER_PARTICIPANT);

      await handlePortalIdleLock();

      await expectAnswersIntact();
    });

    it.each([
      [
        "unlocking with the PIN",
        async () => {
          state.pinUnlock.pin = PIN;
          await handlePINUnlockSubmit();
        },
      ],
      ["cancelling the reset", async () => cancelPINReset()],
    ])(
      "%s withdraws a reset that was waiting for a sign-in",
      async (_name, act) => {
        await leaveAnswersOnDevice();
        clearInMemoryKey();
        sessionStorage.setItem(PENDING_OIDC_PIN_RESET_KEY, PARTICIPANT);
        state.session.token = null;
        state.session.isOfflineMode = true;
        await checkPINWrapper();
        await act();
        expect(sessionStorage.getItem(PENDING_OIDC_PIN_RESET_KEY)).toBeNull();

        actAs(PARTICIPANT);
        await handlePortalIdleLock();
        await expectAnswersIntact();
      }
    );

    it("still resets for the participant who asked and then signed in", async () => {
      await leaveAnswersOnDevice();
      reloadPage();
      sessionStorage.setItem(PENDING_OIDC_PIN_RESET_KEY, PARTICIPANT);
      actAs(PARTICIPANT);

      await checkPINWrapper();

      expect(state.pinSetup.isOpen).toBe(true);
      const [flagged] = await readRawSubmissions();
      expect(flagged.status).toBe("DECRYPTION_ERROR");
      expect(flagged).not.toHaveProperty("answers");
      expect(sessionStorage.getItem(PENDING_OIDC_PIN_RESET_KEY)).toBeNull();
    });
  });

  describe("five-attempt cap (BEAC-NFR-702)", () => {
    const signOfflineWith = (pin) =>
      verifyOfflinePinCredential({ cleanPassword: pin });

    it("pauses offline signing after five wrong PINs, even for the right PIN and after a reload", async () => {
      await setUpPin();
      clearInMemoryKey();
      state.session.isOfflineMode = true;

      for (let attempt = 1; attempt <= 4; attempt++) {
        expect(await signOfflineWith(WRONG_PIN)).toEqual({
          ok: false,
          message: "Signature Verification Rejected: Incorrect Security PIN.",
        });
      }
      const fifth = await signOfflineWith(WRONG_PIN);
      expect(fifth.ok).toBe(false);
      expect(fifth.message).toContain("5 of 5");
      expect(await getPinLockoutState(PARTICIPANT)).toMatchObject({
        failedAttempts: 5,
        isLockedOut: true,
      });

      expect((await signOfflineWith(PIN)).ok).toBe(false);
      expect(getInMemorySessionKey()).toBeNull();

      reloadPage();
      actAs(PARTICIPANT, { token: null, offline: true });
      expect((await signOfflineWith(PIN)).ok).toBe(false);
      expect(getInMemorySessionKey()).toBeNull();
    });

    it("counts wrong PINs from the unlock screen and from signing together", async () => {
      await setUpPin();
      clearInMemoryKey();
      await enterWrongPins(3);
      await signOfflineWith(WRONG_PIN);
      expect(state.pinUnlock.isLockedOut).toBe(false);

      await signOfflineWith(WRONG_PIN);
      expect(state.pinUnlock.isLockedOut).toBe(true);

      state.pinUnlock.pin = PIN;
      await handlePINUnlockSubmit();
      expect(getInMemorySessionKey()).toBeNull();
    });

    it("the right PIN clears the count, and text that isn't a PIN doesn't use up a try", async () => {
      await setUpPin();
      clearInMemoryKey();
      for (let i = 0; i < 4; i++) await signOfflineWith(WRONG_PIN);
      await signOfflineWith("not a pin");

      expect(await signOfflineWith(PIN)).toEqual({ ok: true });
      expect(getInMemorySessionKey()).not.toBeNull();
      expect(await getPinLockoutState(PARTICIPANT)).toMatchObject({
        failedAttempts: 0,
        isLockedOut: false,
      });
    });

    it("keeps a PIN that is typed while the last one is still being checked", async () => {
      await setUpPin();
      clearInMemoryKey();
      state.pinUnlock.pin = WRONG_PIN;
      const checking = handlePINUnlockSubmit();
      expect(state.pinUnlock.pin).toBe("");
      state.pinUnlock.pin = PIN;
      await checking;
      expect(state.pinUnlock.error).toContain("Incorrect security PIN");
      expect(state.pinUnlock.pin).toBe(PIN);
      await handlePINUnlockSubmit();
      expect(getInMemorySessionKey()).not.toBeNull();
    });

    it("locks the signature form at once, before anything can be typed into it and lost", async () => {
      await setUpPin();
      state.session.isOfflineMode = true;
      state.pendingSignableAction = "epro";
      state.activeQuestionnaire = {
        assignment: { id: "assign_01" },
        instrument: { id: "inst_daily_diary", items: {} },
        answers: { vssbp: 121 },
      };
      const sign = () =>
        verifyAndSubmitSignature({
          username: PARTICIPANT,
          password: WRONG_PIN,
          meaningCode: "Initial Questionnaire Completion",
        });

      for (let attempt = 1; attempt <= 2; attempt++) {
        const checking = sign();
        expect(state.signatureBusy).toBe(true);
        // The last attempt's answer must not look like this one's.
        expect(state.modalError).toBe("");
        await checking;
        expect(state.signatureBusy).toBe(false);
        expect(state.modalError).toContain("Incorrect Security PIN");
      }
    });

    it("one participant's lockout does not follow the device to the next participant", async () => {
      await setUpPin(OTHER_PARTICIPANT, PIN);
      reloadPage();
      await setUpPin(PARTICIPANT, "135791");
      await initializeApp();
      clearInMemoryKey();
      await enterWrongPins(5);
      expect(state.pinUnlock.isLockedOut).toBe(true);

      state.session.token = `oidc_${OTHER_PARTICIPANT}`;
      state.session.userId = OTHER_PARTICIPANT;
      await vi.waitFor(() => expect(state.pinUnlock.isOpen).toBe(true));
      expect(state.pinUnlock.isLockedOut).toBe(false);
      state.pinUnlock.pin = PIN;
      await handlePINUnlockSubmit();
      expect(getInMemorySessionKey()).not.toBeNull();

      // The first participant's own count is still there.
      expect(await getPinLockoutState(PARTICIPANT)).toMatchObject({
        failedAttempts: 5,
        isLockedOut: true,
      });
    });
  });

  describe("idle lock without a PIN (BEAC-NFR-702)", () => {
    function fillStores() {
      state.assignments = [{ id: "assign_01", status: "PENDING" }];
      state.submissions = [{ sequence_number: 1, answers: { vssbp: 121 } }];
      state.notifications = [{ id: "n1", message: FREE_TEXT }];
      state.compliance = { compliance_rate: 75 };
      state.consentContent = { consent_revision: "v3.0", clauses: [] };
      state.walletBalance = 120;
      state.draftPresence = { assign_01: true };
      state.activeQuestionnaire = {
        assignment: { id: "assign_01" },
        instrument: {
          id: "inst_daily_diary",
          items: { symptom_note: { type: "text" } },
        },
        answers: { symptom_note: FREE_TEXT },
      };
      state.signatureModalOpen = true;
    }

    function expectStoresEmpty() {
      expect(state.session.userId).toBeNull();
      expect(state.session.token).toBeNull();
      expect(state.assignments).toEqual([]);
      expect(state.submissions).toEqual([]);
      expect(state.notifications).toEqual([]);
      expect(state.compliance).toBeNull();
      expect(state.consentContent).toBeNull();
      expect(state.walletBalance).toBeNull();
      expect(state.draftPresence).toEqual({});
      expect(state.activeQuestionnaire).toBeNull();
      expect(state.signatureModalOpen).toBe(false);
      expect(JSON.stringify(state)).not.toContain(FREE_TEXT);
    }

    it("shows a lock screen that can't be dismissed and empties every store behind it", async () => {
      actAs(PARTICIPANT);
      await initializeApp();
      fillStores();
      // Views stay mounted, so what was drawn into them is still in the page.
      const drawnByHand = [
        "questionnaire-form-container",
        "consent-clauses-container",
        "consent-questions-container",
        "compliance-rate-pct",
        "portal-ledger-timeline",
      ];
      for (const id of drawnByHand) {
        document.getElementById(id).innerHTML = `<p>${FREE_TEXT}</p>`;
      }

      await handlePortalIdleLock();

      expectStoresEmpty();
      const dialog = await vi.waitFor(() => {
        const el = document.getElementById("portal-idle-lock-modal");
        expect(el).not.toBeNull();
        return el;
      });
      expect(document.getElementById("btn-idle-lock-signin")).not.toBeNull();
      // Unsaved answers can't be kept without a PIN, so the participant is told.
      expect(document.getElementById("idle-lock-unsaved")).not.toBeNull();

      dialog.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true })
      );
      dialog.click();
      await new Promise((resolve) => setTimeout(resolve, 20));
      expect(document.getElementById("portal-idle-lock-modal")).not.toBeNull();
      expect(document.body.textContent).not.toContain(FREE_TEXT);
    });

    it("keeps the participant's encrypted database on the device", async () => {
      actAs(PARTICIPANT);
      await initSessionKey("no-pin-seed", PARTICIPANT);
      await queueDiary();
      await handlePortalIdleLock();
      expect(getInMemorySessionKey()).toBeNull();
      expect(await readRawSubmissions()).toHaveLength(1);
    });

    it("a reload does not get past the lock on a sign-in the browser remembers", async () => {
      const initCalls = [];
      window.Keycloak = class {
        async init(options) {
          initCalls.push(options);
          const remembered = options.onLoad === "check-sso";
          this.authenticated = remembered;
          this.token = remembered ? "remembered_token" : null;
          this.tokenParsed = remembered ? { sub: PARTICIPANT } : null;
          this.subject = remembered ? PARTICIPANT : null;
          return remembered;
        }
        async updateToken() {
          return false;
        }
      };

      actAs(PARTICIPANT);
      await handlePortalIdleLock();
      reloadPage();
      delete window.keycloakInstance;

      // The branch that a deployed build runs.
      delete window.__MOCK_TEST_ENV__;
      await signIn();

      expect(initCalls).toHaveLength(1);
      expect(state.session.token).toBeNull();
      expect(state.session.userId).toBeNull();
    });

    it("signing in again comes back to the portal, not to the notice shown while signed out", async () => {
      window.keycloakInstance = { login: vi.fn() };
      const loginOptions = window.keycloakInstance.login.mock.calls;
      const search = "?studyId=CADENCE-101&screen=consent";

      actAs(PARTICIPANT);
      await handlePortalIdleLock();
      // The locked portal is opened again in a new tab.
      sessionStorage.clear();
      delete window.__MOCK_TEST_ENV__;
      window.history.replaceState(null, "", `/unavailable${search}`);
      await login();

      expect(loginOptions).toHaveLength(1);
      expect(loginOptions[0][0].prompt).toBe("login");
      const comesBackTo = new URL(loginOptions[0][0].redirectUri);
      expect(comesBackTo.pathname).not.toContain("unavailable");
      expect(comesBackTo.search).toBe(search);
    });

    it("forgets wallet request keys on sign-out, and keeps them when the session only locked", async () => {
      const record = JSON.stringify({ fingerprint: PARTICIPANT, key: "k1" });
      sessionStorage.setItem(EXPENSE_KEY, record);
      sessionStorage.setItem(DISBURSE_KEY, record);
      actAs(PARTICIPANT);

      await handlePortalIdleLock();
      expect(sessionStorage.getItem(DISBURSE_KEY)).toBe(record);
      expect(sessionStorage.getItem(EXPENSE_KEY)).toBe(record);

      actAs(PARTICIPANT);
      await logout({ confirmed: true });
      expect(sessionStorage.getItem(DISBURSE_KEY)).toBeNull();
      expect(sessionStorage.getItem(EXPENSE_KEY)).toBeNull();
    });
  });
});
