import "fake-indexeddb/auto";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createApp, nextTick } from "vue";
import {
  PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT,
  requestStepUpSignature,
} from "../src/api/signatureVerification.js";
import SignatureModal from "../src/components/SignatureModal.vue";
import {
  closeSignatureModal,
  openSignatureModal,
  verifyAndSubmitSignature,
} from "../src/features/signature.js";
import { syncOfflineQueue } from "../src/features/sync.js";
import { pinia } from "../src/stores/pinia.js";
import { state } from "../src/stores/state.js";
import {
  clearAllSubmissions,
  clearInMemoryKey,
  clearSessionKey,
  getAllSubmissions,
  initSessionKey,
  setActiveUserId,
} from "../src/sync-queue.js";

function mountModal() {
  const host = document.createElement("div");
  document.body.appendChild(host);
  const app = createApp(SignatureModal);
  app.use(pinia);
  app.mount(host);
  return {
    host,
    query: (selector) => host.querySelector(selector),
    unmount: () => {
      app.unmount();
      host.remove();
    },
  };
}

describe("Participant-edge direct online ePRO signing & promoted ClinicalSignatureModal", () => {
  let originalFetch;

  beforeEach(async () => {
    originalFetch = globalThis.fetch;
    document.body.innerHTML = `<div id="toast-container"></div>`;
    state.session.userId = "subject_epro_01";
    state.session.studyId = "STUDY-EPRO-99";
    state.session.siteId = "SITE-01";
    state.session.token = "participant-oidc-jwt"; // pragma: allowlist secret
    state.session.isOfflineMode = false;
    state.session.isDemoMode = false;
    state.pendingReconsent = null;
    state.consentContent = {
      study_id: "STUDY-EPRO-99",
      consent_revision: "v1.0",
    };
    state.modalError = "";
    state.signatureModalOpen = false;
    state.signatureBusy = false;
    Object.defineProperty(window.navigator, "onLine", {
      value: true,
      configurable: true,
    });
    setActiveUserId("subject_epro_01");
    await initSessionKey("epro-online-test-seed", "subject_epro_01");
    await clearAllSubmissions();
  });

  afterEach(async () => {
    globalThis.fetch = originalFetch;
    closeSignatureModal();
    clearSessionKey("subject_epro_01");
    await clearAllSubmissions();
    vi.restoreAllMocks();
  });

  it("defaults requestStepUpSignature unconditionally to /api/v1/participant/auth/signature-verification when endpoint is omitted", async () => {
    const requestedUrls = [];
    globalThis.fetch = vi.fn(async (url, init) => {
      requestedUrls.push({ url: String(url), body: JSON.parse(init.body) });
      return {
        ok: true,
        status: 200,
        json: async () => ({ sig_token: "participant-step-up-token-1" }),
      };
    });

    const result = await requestStepUpSignature({
      username: "subject_epro_01",
      password: "ValidPassword!1", // pragma: allowlist secret
      action: "/api/v1/participant/studies/STUDY-EPRO-99/epro/submissions",
      semanticAction: "beacon.epro.submit",
    });

    expect(result.sig_token).toBe("participant-step-up-token-1");
    expect(requestedUrls).toHaveLength(1);
    expect(requestedUrls[0].url).toContain(
      PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT
    );
    expect(requestedUrls[0].url).not.toContain(
      "/api/v1/auth/signature-verification"
    );
    expect(requestedUrls[0].body).toMatchObject({
      action: "/api/v1/participant/studies/STUDY-EPRO-99/epro/submissions",
      semantic_action: "beacon.epro.submit",
    });
  });

  it("submits online ePRO directly with in-memory X-Sig-Token and marks COMPLETED only on confirmed server persistence", async () => {
    const assignment = {
      id: "assign_direct_01",
      instrument_id: "inst_pain_diary",
      status: "PENDING",
    };
    state.assignments = [assignment];
    state.activeQuestionnaire = {
      assignment,
      instrument: {
        id: "inst_pain_diary",
        name: "Daily Pain Diary",
        version: "Version 2.0",
        items: { pain_score: { type: "number", label: "Pain Score" } },
      },
      answers: { pain_score: 4 },
    };

    const calls = [];
    globalThis.fetch = vi.fn(async (url, init) => {
      const urlStr = String(url);
      calls.push({ url: urlStr, headers: init?.headers, body: init?.body });
      if (urlStr.includes("api/v1/participant/auth/signature-verification")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ sig_token: "ephemeral-epro-jwt-42" }),
        };
      }
      if (
        urlStr.includes(
          "api/v1/participant/studies/STUDY-EPRO-99/epro/submissions"
        )
      ) {
        return {
          ok: true,
          status: 201,
          json: async () => ({
            recordId: "epro-rec-001",
            outcome: "ACCEPTED",
            accepted: true,
          }),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    openSignatureModal("epro");
    await verifyAndSubmitSignature({
      username: "subject_epro_01",
      password: "ParticipantSecret!42", // pragma: allowlist secret
      meaningCode: "Initial Questionnaire Completion",
    });

    expect(state.signatureModalOpen).toBe(false);
    expect(assignment.status).toBe("COMPLETED");
    expect(state.activeQuestionnaire).toBeNull();

    const submitCall = calls.find((c) =>
      c.url.includes(
        "api/v1/participant/studies/STUDY-EPRO-99/epro/submissions"
      )
    );
    expect(submitCall).toBeDefined();
    expect(submitCall.headers?.["X-Sig-Token"]).toBe("ephemeral-epro-jwt-42");

    // Zero offline queue entries created for confirmed direct online submission
    expect(await getAllSubmissions()).toHaveLength(0);
    // Token never leaked into localStorage or audit ledger
    expect(JSON.stringify(state.ledgerBlocks)).not.toContain(
      "ephemeral-epro-jwt-42"
    );
  });

  it("discards single-use sig_token on transient network failure and queues encrypted answers offline without persisting sig_token", async () => {
    const assignment = {
      id: "assign_transient_02",
      instrument_id: "inst_pain_diary",
      status: "PENDING",
    };
    state.assignments = [assignment];
    state.activeQuestionnaire = {
      assignment,
      instrument: {
        id: "inst_pain_diary",
        name: "Daily Pain Diary",
        items: { pain_score: { type: "number", label: "Pain Score" } },
      },
      answers: { pain_score: 6 },
    };

    const secretToken = "transient-single-use-sig-token-999"; // pragma: allowlist secret
    globalThis.fetch = vi.fn(async (url) => {
      const urlStr = String(url);
      if (urlStr.includes("api/v1/participant/auth/signature-verification")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ sig_token: secretToken }),
        };
      }
      if (urlStr.includes("epro/submissions")) {
        throw new TypeError("Failed to fetch");
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    openSignatureModal("epro");
    await verifyAndSubmitSignature({
      username: "subject_epro_01",
      password: "ParticipantSecret!42", // pragma: allowlist secret
      meaningCode: "Initial Questionnaire Completion",
    });

    // Must remain PENDING_SYNC (never COMPLETED without server confirmation)
    expect(assignment.status).toBe("PENDING_SYNC");
    const queued = await getAllSubmissions();
    expect(queued).toHaveLength(1);
    expect(queued[0].assignment_id).toBe("assign_transient_02");
    expect(JSON.stringify(queued)).not.toContain(secretToken);
    expect(JSON.stringify(state.ledgerBlocks)).not.toContain(secretToken);
  });

  it("renders promoted ClinicalSignatureModal with locked signer, zero #sign-username, no TOTP, and offline numeric Security PIN mode", async () => {
    state.session.isOfflineMode = true;
    Object.defineProperty(window.navigator, "onLine", {
      value: false,
      configurable: true,
    });
    state.activeQuestionnaire = {
      assignment: { id: "assign_pin_03", status: "PENDING" },
      instrument: {
        id: "inst_pain_diary",
        name: "Evening Symptom Diary",
        version: "Version 3.1",
      },
      answers: {},
    };

    openSignatureModal("epro");
    const modal = mountModal();
    await nextTick();

    expect(modal.query("#sign-username")).toBeNull();
    expect(modal.query("#sig-totp")).toBeNull();
    expect(
      modal.query('[data-testid="sig-authenticated-signer"]')?.textContent
    ).toContain("subject_epro_01");
    expect(
      modal.query('[data-testid="sig-record-title"]')?.textContent
    ).toContain("Evening Symptom Diary");
    expect(modal.query('label[for="sig-password"]')?.textContent).toContain(
      "Security PIN"
    );
    expect(modal.query("#sig-password")?.getAttribute("inputmode")).toBe(
      "numeric"
    );

    modal.unmount();
  });

  it("reconciles transient-fallback PENDING_SYNC diaries to COMPLETED via /offline-submissions without unsigned /epro/submissions calls", async () => {
    const assignment = {
      id: "assign_transient_sync_04",
      instrument_id: "inst_pain_diary",
      status: "PENDING",
    };
    state.assignments = [assignment];
    state.activeQuestionnaire = {
      assignment,
      instrument: {
        id: "inst_pain_diary",
        name: "Daily Pain Diary",
        items: { pain_score: { type: "number", label: "Pain Score" } },
      },
      answers: { pain_score: 5 },
    };

    const secretToken = "transient-sync-sig-token-123"; // pragma: allowlist secret
    globalThis.fetch = vi.fn(async (url) => {
      const urlStr = String(url);
      if (urlStr.includes("api/v1/participant/auth/signature-verification")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ sig_token: secretToken }),
        };
      }
      if (urlStr.includes("epro/submissions")) {
        throw new TypeError("Failed to fetch");
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    openSignatureModal("epro");
    await verifyAndSubmitSignature({
      username: "subject_epro_01",
      password: "ParticipantSecret!42", // pragma: allowlist secret
      meaningCode: "Initial Questionnaire Completion",
    });

    expect(assignment.status).toBe("PENDING_SYNC");

    const syncCalls = [];
    globalThis.fetch = vi.fn(async (url) => {
      const urlStr = String(url);
      syncCalls.push(urlStr);
      if (urlStr.includes("offline-submissions")) {
        return {
          ok: true,
          status: 201,
          json: async () => ({
            accepted: true,
            wasDuplicateReplay: false,
            receiptId: "offline-receipt-777",
          }),
        };
      }
      return {
        ok: false,
        status: 401,
        json: async () => ({ error: "REAUTHENTICATION_REQUIRED" }),
      };
    });

    await syncOfflineQueue(false, { noRetry: true });

    expect(
      syncCalls.filter((u) => u.includes("offline-submissions"))
    ).toHaveLength(1);
    expect(
      syncCalls.filter((u) => u.includes("epro/submissions"))
    ).toHaveLength(0);
    expect(assignment.status).toBe("COMPLETED");
  });

  it("prevents Escape from dismissing lazy-loaded SignatureModal while signatureBusy is true", async () => {
    state.activeQuestionnaire = {
      assignment: { id: "assign_busy_05", status: "PENDING" },
      instrument: {
        id: "inst_pain_diary",
        name: "Daily Pain Diary",
        version: "Version 1.0",
      },
      answers: { pain_score: 2 },
    };

    // Simulate lazy defineAsyncComponent: openSignatureModal runs before #portal-sign-modal is in DOM
    openSignatureModal("epro");
    const modal = mountModal();
    await nextTick();

    state.signatureBusy = true;
    await nextTick();

    document.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true })
    );
    window.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true })
    );
    await nextTick();

    expect(state.signatureModalOpen).toBe(true);

    state.signatureBusy = false;
    await nextTick();
    modal.unmount();
  });

  describe("one diary, one record, under the consent the participant signed (CAD-3319)", () => {
    const STUDY_PATH = "api/v1/participant/studies/STUDY-EPRO-99";
    const reply = (body, status = 200) => ({
      ok: status < 400,
      status,
      json: async () => body,
    });

    function openDiary(answers = { pain_score: 6 }) {
      const assignment = {
        id: "assign_once_06",
        instrument_id: "inst_pain_diary",
        status: "PENDING",
      };
      state.assignments = [assignment];
      state.activeQuestionnaire = {
        assignment,
        instrument: {
          id: "inst_pain_diary",
          name: "Daily Pain Diary",
          items: { pain_score: { type: "number", label: "Pain Score" } },
        },
        answers,
      };
      openSignatureModal("epro");
      return assignment;
    }

    function signDiary() {
      return verifyAndSubmitSignature({
        username: "subject_epro_01",
        password: "ParticipantSecret!42", // pragma: allowlist secret
        meaningCode: "Initial Questionnaire Completion",
      });
    }

    /** Answers each call by path. `submit` and `sync` may throw to drop the connection. */
    function serve({ eligibility, submit, sync }) {
      const sent = { stepUps: 0, submissions: [], envelopes: [] };
      globalThis.fetch = vi.fn(async (url, init) => {
        const path = String(url);
        if (path.endsWith(`${STUDY_PATH}/eligibility`)) return eligibility();
        if (path.includes("auth/signature-verification")) {
          sent.stepUps += 1;
          return reply({ sig_token: `sig-${sent.stepUps}` });
        }
        if (path.endsWith(`${STUDY_PATH}/epro/submissions`)) {
          sent.submissions.push(JSON.parse(init.body));
          return submit(sent.submissions.length);
        }
        if (path.endsWith(`${STUDY_PATH}/offline-submissions`)) {
          sent.envelopes.push(JSON.parse(init.body));
          return sync();
        }
        return reply({});
      });
      return sent;
    }

    const signedRevision = () => reply({ activeConsentRevision: "v2.0" });
    const accepted = () =>
      reply({ accepted: true, outcome: "ACCEPTED", recordId: "r1" }, 201);
    const dropConnection = () => {
      throw new TypeError("Failed to fetch");
    };

    it("names the revision the participant signed, not the newest published form", async () => {
      state.consentContent.consent_revision = "v3.0";
      const sent = serve({ eligibility: signedRevision, submit: accepted });
      openDiary();
      await signDiary();

      expect(sent.submissions).toHaveLength(1);
      expect(sent.submissions[0].consentRevision).toBe("v2.0");
      expect(state.signatureModalOpen).toBe(false);
    });

    it("sends nothing and keeps the answers when the signed revision is unknown", async () => {
      state.consentContent = null;
      const sent = serve({
        eligibility: () => reply({ error: "unavailable" }, 503),
        submit: accepted,
      });
      const assignment = openDiary();
      await signDiary();

      expect(sent.stepUps).toBe(0);
      expect(sent.submissions).toEqual([]);
      expect(state.signatureModalOpen).toBe(true);
      expect(state.modalError).toContain("could not confirm your signed");
      expect(state.activeQuestionnaire.answers).toEqual({ pain_score: 6 });
      expect(assignment.status).toBe("PENDING");
      expect(await getAllSubmissions()).toEqual([]);
    });

    it("queues a dropped submission under the same key and time, so the server can recognise it", async () => {
      const sent = serve({
        eligibility: signedRevision,
        submit: dropConnection,
        sync: () => reply({ accepted: true, wasDuplicateReplay: true }),
      });
      const assignment = openDiary();
      await signDiary();

      const [attempt] = sent.submissions;
      const [queued] = await getAllSubmissions();
      expect(queued).toMatchObject({
        status: "QUEUED",
        idempotency_key: attempt.idempotencyKey,
        device_timestamp: attempt.deviceTimestampUtc,
      });
      expect(state.signatureModalOpen).toBe(false);

      await syncOfflineQueue(false, { noRetry: true });
      expect(sent.envelopes).toHaveLength(1);
      expect(sent.envelopes[0]).toMatchObject({
        consentRevision: "v2.0",
        submissions: [
          {
            idempotencyKey: attempt.idempotencyKey,
            deviceTimestampUtc: attempt.deviceTimestampUtc,
            answersJson: attempt.answersJson,
            consentRevision: "v2.0",
          },
        ],
      });
      expect((await getAllSubmissions())[0].status).toBe("DUPLICATE_REPLAY");
      expect(assignment.status).toBe("COMPLETED");
    });

    it("keeps the signature window and the answers when neither the server nor the device took them", async () => {
      const sent = serve({
        eligibility: signedRevision,
        submit: (attempt) => (attempt === 1 ? dropConnection() : accepted()),
      });
      const assignment = openDiary();
      // A locked vault can't store the answers.
      clearInMemoryKey();
      await signDiary();

      expect(state.signatureModalOpen).toBe(true);
      expect(state.signatureBusy).toBe(false);
      expect(state.modalError).toContain("Could not queue submission locally");
      expect(state.activeQuestionnaire.answers).toEqual({ pain_score: 6 });
      expect(assignment.status).toBe("PENDING");

      // The first request may have arrived, so signing again repeats it.
      await signDiary();
      expect(sent.submissions).toHaveLength(2);
      expect(sent.submissions[1]).toEqual(sent.submissions[0]);
      expect(state.signatureModalOpen).toBe(false);
      expect(assignment.status).toBe("COMPLETED");
    });

    it("starts a new record when the answers changed after a dropped attempt", async () => {
      const sent = serve({
        eligibility: signedRevision,
        submit: (attempt) => (attempt === 1 ? dropConnection() : accepted()),
      });
      openDiary();
      clearInMemoryKey();
      await signDiary();
      state.activeQuestionnaire.answers = { pain_score: 7 };
      await new Promise((resolve) => setTimeout(resolve, 5));
      await signDiary();

      const [first, second] = sent.submissions;
      expect(second.answersJson).toBe('{"pain_score":7}');
      expect(second.idempotencyKey).not.toBe(first.idempotencyKey);
    });

    it("keeps queued answers waiting, instead of guessing, while the signed revision is unknown", async () => {
      let known = false;
      const sent = serve({
        eligibility: () =>
          known ? signedRevision() : reply({ error: "unavailable" }, 503),
        submit: dropConnection,
        sync: () => reply({ accepted: true, receiptId: "receipt-1" }, 201),
      });
      known = true;
      openDiary();
      await signDiary();

      known = false;
      state.consentContent = null;
      await syncOfflineQueue(false, { noRetry: true });
      expect(sent.envelopes).toEqual([]);
      expect((await getAllSubmissions())[0]).toMatchObject({
        status: "QUEUED",
        answers: { pain_score: 6 },
      });

      known = true;
      await syncOfflineQueue(false, { noRetry: true });
      expect(sent.envelopes[0].consentRevision).toBe("v2.0");
      expect((await getAllSubmissions())[0].status).toBe("CREATED");
    });
  });
});
