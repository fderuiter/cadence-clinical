// CAD-3319 follow-up: what a sign-in may and may not do for a participant who has
// entered five wrong PINs (ADR-2360, amendment of 2026-12-28).
import "fake-indexeddb/auto";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { nextTick } from "vue";

import { login, restoreSession, signIn } from "../src/features/auth.js";
import {
  checkPINWrapper,
  handlePINSetupSubmit,
  handlePINUnlockSubmit,
  initializeApp,
  resetAllParticipantStores,
  state,
  unmountApp,
} from "../src/index.js";
import { signInForNewTries } from "../src/features/pin.js";
import { resetPortalRouterForTests } from "../src/router/index.js";
import {
  clearInMemoryKey,
  closeAllDatabases,
  destroyParticipantDatabase,
  getAllSubmissions,
  getDraft,
  getInMemorySessionKey,
  getPinLockoutState,
  getQueuedSubmissions,
  openDatabase,
  queueSubmission,
  saveDraft,
  setActiveUserId,
} from "../src/sync-queue.js";

const PARTICIPANT = "subj_retry_01";
const OTHER_PARTICIPANT = "subj_retry_02";
const STUDY = "CADENCE-101";
const PIN = "246810";
const WRONG_PIN = "111111";
const FREE_TEXT = "Dizzy after the evening dose";
const MINUTE = 60;
const HOUR = 60 * MINUTE;

/** The identity provider: its own clock, and the sign-in the browser remembers. */
const idp = { now: 0, remembered: null, reachable: true };

/** The participant types their password at the identity provider. */
function enterPassword(sub = PARTICIPANT, { studies = [STUDY] } = {}) {
  idp.now += 30;
  idp.remembered = { sub, studies, authTime: idp.now };
  idp.now += 2;
}

class KeycloakStub {
  async init() {
    if (!idp.reachable) throw new Error("Network Error");
    const { remembered, now } = idp;
    this.authenticated = Boolean(remembered);
    if (!remembered) return false;
    this.subject = remembered.sub;
    this.token = `access_${remembered.sub}_${now}`;
    this.tokenParsed = {
      sub: remembered.sub,
      study_ids: remembered.studies,
      iat: now,
    };
    this.idTokenParsed = {
      sub: remembered.sub,
      iat: now,
      ...(remembered.authTime ? { auth_time: remembered.authTime } : {}),
    };
    return true;
  }
  async updateToken() {
    return false;
  }
}

/** Opens the page as a deployed build does: nothing in memory, then the sign-in check. */
async function openPortal() {
  clearInMemoryKey();
  closeAllDatabases();
  resetAllParticipantStores({ preserveDemoDefaults: false });
  setActiveUserId(null);
  delete window.keycloakInstance;
  delete window.__MOCK_TEST_ENV__;
  window.Keycloak = KeycloakStub;
  try {
    await restoreSession();
    await signIn();
  } finally {
    window.__MOCK_TEST_ENV__ = true;
  }
  await checkPINWrapper();
}

function setOnline(online) {
  idp.reachable = online;
  vi.spyOn(navigator, "onLine", "get").mockReturnValue(online);
}

async function choosePin(pin = PIN) {
  expect(state.pinSetup.isOpen).toBe(true);
  state.pinSetup.pin = pin;
  state.pinSetup.confirmPin = pin;
  await handlePINSetupSubmit();
  expect(getInMemorySessionKey()).not.toBeNull();
}

async function enterPin(pin) {
  state.pinUnlock.pin = pin;
  await handlePINUnlockSubmit();
}

async function enterFiveWrongPins() {
  for (let i = 0; i < 5; i++) await enterPin(WRONG_PIN);
}

async function leaveAnswersOnDevice() {
  await queueSubmission({
    subject_id: PARTICIPANT,
    diary_id: "inst_daily_diary",
    assignment_id: "assign_01",
    answers: { vssbp: 121, symptom_note: FREE_TEXT },
    change_reason: "Initial Questionnaire Completion",
    username: PARTICIPANT,
  });
  await saveDraft("assign_02", { vssbp: "118" });
}

/** Signed in, PIN chosen, answers waiting on the device, then five wrong PINs. */
async function lockOutWithUnsentAnswers() {
  enterPassword();
  await openPortal();
  await choosePin();
  await leaveAnswersOnDevice();
  idp.now += HOUR;
  await openPortal();
  await enterFiveWrongPins();
  expectLockedOut();
}

function expectLockedOut() {
  expect(state.pinUnlock.isOpen).toBe(true);
  expect(state.pinUnlock.isLockedOut).toBe(true);
  expect(getInMemorySessionKey()).toBeNull();
}

function expectNewTries() {
  expect(state.pinUnlock.isOpen).toBe(true);
  expect(state.pinUnlock.isLockedOut).toBe(false);
  expect(state.pinUnlock.failedAttempts).toBe(0);
  // The sign-in gave tries back. It did not open the vault.
  expect(getInMemorySessionKey()).toBeNull();
}

async function expectAnswersIntact() {
  await enterPin(PIN);
  expect(state.pinUnlock.isOpen).toBe(false);
  const [queued] = await getAllSubmissions();
  expect(queued).toMatchObject({
    status: "QUEUED",
    answers: { vssbp: 121, symptom_note: FREE_TEXT },
  });
  expect(await getDraft("assign_02")).toEqual({ vssbp: "118" });
}

describe("New PIN tries after an online sign-in (CAD-3319, ADR-2360)", () => {
  beforeEach(async () => {
    window.__MOCK_TEST_ENV__ = true;
    Object.assign(idp, { now: 1_800_000_000, remembered: null });
    resetPortalRouterForTests();
    localStorage.clear();
    sessionStorage.clear();
    clearInMemoryKey();
    closeAllDatabases();
    resetAllParticipantStores({ preserveDemoDefaults: false });
    for (const userId of [PARTICIPANT, OTHER_PARTICIPANT]) {
      await destroyParticipantDatabase(userId);
    }
    setActiveUserId(null);
    setOnline(true);
    document.body.innerHTML = `<div id="app"></div>`;
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: false,
      status: 503,
      json: async () => ({}),
    });
  });

  afterEach(() => {
    unmountApp();
    window.__MOCK_TEST_ENV__ = true;
    delete window.Keycloak;
    delete window.keycloakInstance;
    vi.useRealTimers();
    vi.restoreAllMocks();
    document.body.innerHTML = "";
  });

  it("gives five new tries after a fresh sign-in, and the PIN then opens the unsent answers", async () => {
    await lockOutWithUnsentAnswers();

    enterPassword();
    await openPortal();

    expectNewTries();
    const [stillLocked] = await getAllSubmissions();
    expect(stillLocked.locked).toBe(true);
    expect(stillLocked).not.toHaveProperty("answers");

    for (let i = 0; i < 4; i++) await enterPin(WRONG_PIN);
    expect(state.pinUnlock.isLockedOut).toBe(false);
    await expectAnswersIntact();
  });

  it("works when the five wrong PINs were entered offline", async () => {
    enterPassword();
    await openPortal();
    await choosePin();
    await leaveAnswersOnDevice();
    setOnline(false);
    await openPortal();
    await enterFiveWrongPins();
    expectLockedOut();

    setOnline(true);
    enterPassword();
    await openPortal();

    expectNewTries();
    await expectAnswersIntact();
  });

  it("a session that was already open does not lift the lock, however often the page reloads", async () => {
    await lockOutWithUnsentAnswers();

    for (let reload = 0; reload < 3; reload++) {
      idp.now += 5;
      await openPortal();
      expect(state.session.token).not.toBeNull();
      expectLockedOut();
      await enterPin(PIN);
      expectLockedOut();
    }
    expect(await getPinLockoutState(PARTICIPANT)).toMatchObject({
      failedAttempts: 5,
      isLockedOut: true,
    });
  });

  it("changing the device's clock does not make an open session look new", async () => {
    await lockOutWithUnsentAnswers();

    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(Date.now() + 365 * 24 * HOUR * 1000);
    await openPortal();
    expectLockedOut();

    vi.setSystemTime(Date.now() - 2 * 365 * 24 * HOUR * 1000);
    await openPortal();
    expectLockedOut();
  });

  it("an open session that this device had not seen before does not lift the lock", async () => {
    await lockOutWithUnsentAnswers();

    // Signed in somewhere else in the same browser, a while ago.
    enterPassword();
    idp.now += 10 * MINUTE;
    await openPortal();

    expectLockedOut();
  });

  it("each sign-in gives new tries only once", async () => {
    await lockOutWithUnsentAnswers();
    enterPassword();
    await openPortal();
    expectNewTries();

    await enterFiveWrongPins();
    expectLockedOut();
    idp.now += 5;
    await openPortal();
    expectLockedOut();
  });

  it("a device with no recorded sign-in records the first one and gives tries from the next", async () => {
    await lockOutWithUnsentAnswers();
    // As left by a build from before sign-ins were recorded.
    const db = await openDatabase(PARTICIPANT);
    await new Promise((resolve, reject) => {
      const tx = db.transaction("config", "readwrite");
      tx.objectStore("config").delete("pin_sign_in");
      tx.oncomplete = resolve;
      tx.onerror = () => reject(tx.error);
    });

    enterPassword();
    await openPortal();
    expectLockedOut();
    enterPassword();
    await openPortal();
    expectNewTries();
  });

  it("a sign-in that does not say when the password was entered gives nothing", async () => {
    await lockOutWithUnsentAnswers();
    enterPassword();
    delete idp.remembered.authTime;
    await openPortal();
    expectLockedOut();
  });

  it("another participant's sign-in neither lifts the lock nor shows the answers", async () => {
    await lockOutWithUnsentAnswers();

    enterPassword(OTHER_PARTICIPANT);
    await openPortal();

    expect(state.session.userId).toBe(OTHER_PARTICIPANT);
    expect(state.pinUnlock.isOpen).toBe(false);
    await choosePin("135791");
    expect(await getAllSubmissions()).toEqual([]);
    expect(await getDraft("assign_02")).toBeNull();
    expect(JSON.stringify(state)).not.toContain(FREE_TEXT);
    expect(await getPinLockoutState(PARTICIPANT)).toMatchObject({
      failedAttempts: 5,
      isLockedOut: true,
    });

    // The first participant can still come back for their own answers.
    enterPassword();
    await openPortal();
    expectNewTries();
    await expectAnswersIntact();
  });

  it("a sign-in that is no longer in the same study does not lift the lock", async () => {
    await lockOutWithUnsentAnswers();

    enterPassword(PARTICIPANT, { studies: ["CADENCE-202"] });
    await openPortal();
    expectLockedOut();
    enterPassword(PARTICIPANT, { studies: ["CADENCE-202"] });
    await openPortal();
    expectLockedOut();

    enterPassword(PARTICIPANT, { studies: ["CADENCE-202", STUDY] });
    await openPortal();
    expectNewTries();
  });

  it("offline, the lock stays through reloads and the right PIN stays refused", async () => {
    await lockOutWithUnsentAnswers();
    setOnline(false);
    await openPortal();
    expect(state.session.isOfflineMode).toBe(true);
    expectLockedOut();
    await enterPin(PIN);
    expectLockedOut();
  });

  it("stops after three sets of new tries in a row, and the right PIN starts that count again", async () => {
    await lockOutWithUnsentAnswers();
    const signInAgain = async () => {
      enterPassword();
      await openPortal();
    };

    await signInAgain();
    expectNewTries();
    await enterPin(PIN);
    idp.now += HOUR;
    await openPortal();
    await enterFiveWrongPins();

    for (let set = 1; set <= 3; set++) {
      await signInAgain();
      expectNewTries();
      await enterFiveWrongPins();
      expectLockedOut();
    }
    await signInAgain();
    expectLockedOut();
    expect(state.pinUnlock.error).not.toContain("Sign in again");
    // Nothing was erased: that still takes the participant's own reset.
    const [kept] = await getQueuedSubmissions();
    expect(kept.locked).toBe(true);
    expect(kept.unrecoverable).toBeFalsy();
  });

  it("tells the participant when the sign-in they were sent to gave nothing", async () => {
    await lockOutWithUnsentAnswers();
    window.keycloakInstance = { login: vi.fn() };
    await signInForNewTries();
    expect(window.keycloakInstance.login).toHaveBeenCalledOnce();

    // They came back without entering the password.
    await openPortal();
    expectLockedOut();
    expect(state.pinUnlock.error).toContain("did not give you new tries");
    await openPortal();
    expect(state.pinUnlock.error).not.toContain("did not give you new tries");
  });

  it("asks the identity provider for the password when the PIN is paused", async () => {
    await lockOutWithUnsentAnswers();
    window.keycloakInstance = { login: vi.fn() };
    await login();
    expect(window.keycloakInstance.login).toHaveBeenCalledWith(
      expect.objectContaining({ prompt: "login" })
    );
  });

  describe("lock screen", () => {
    async function showLockScreen() {
      enterPassword();
      await openPortal();
      await choosePin();
      await initializeApp();
      clearInMemoryKey();
      await checkPINWrapper();
      await enterFiveWrongPins();
      await nextTick();
    }
    const byId = (id) => document.getElementById(id);

    it("offers the sign-in first and keeps the reset with its warning", async () => {
      await showLockScreen();

      const signInButton = byId("btn-pin-sign-in-new-tries");
      expect(signInButton).not.toBeNull();
      expect(document.activeElement).toBe(signInButton);
      expect(byId("pin-lockout-banner").textContent).toContain(
        "unsent answers stay on this device"
      );

      byId("btn-pin-unlock-reset").click();
      await nextTick();
      expect(byId("pin-reset-warning").textContent).toContain(
        "will permanently clear unsent survey drafts"
      );
    });

    it("goes to the sign-in when online and explains itself when offline", async () => {
      await showLockScreen();
      window.keycloakInstance = { login: vi.fn() };

      setOnline(false);
      state.session.isOfflineMode = true;
      byId("btn-pin-sign-in-new-tries").click();
      await vi.waitFor(() =>
        expect(byId("pin-unlock-error").textContent).toContain("offline")
      );
      expect(window.keycloakInstance.login).not.toHaveBeenCalled();

      setOnline(true);
      state.session.isOfflineMode = false;
      byId("btn-pin-sign-in-new-tries").click();
      await vi.waitFor(() =>
        expect(window.keycloakInstance.login).toHaveBeenCalledOnce()
      );
    });
  });
});
