import { describe, it, expect, beforeEach, vi } from "vitest";
import {
  state,
  openReconsentModal,
  _closeReconsentModal,
  submitReconsentSignature,
  renderInbox,
} from "../src/index.js";

describe("Subject Portal Immediate Re-Consent Workflow", () => {
  beforeEach(() => {
    if (typeof window !== "undefined") {
      window.__MOCK_TEST_ENV__ = true;
    }
    // Reset state before each test
    state.session.isDemoMode = true;
    state.session.token = null;
    state.pendingReconsent = null;
    state.reconsentModalOpen = false;
    state.reconsentModalError = "";
    state.reconsentForm.username = "";
    state.reconsentForm.password = "";
    state.reconsentForm.reason = "Protocol Amendment Re-Consent Acknowledgment";
    state.reconsentForm.customReason = "";
    state.consentSigned = false;
    state.ledgerBlocks = [];
    state.notifications = [];
  });

  it("opens interactive reconsent modal with default requirement payload", () => {
    openReconsentModal();
    expect(state.reconsentModalOpen).toBe(true);
    expect(state.pendingReconsent).not.toBeNull();
    expect(state.pendingReconsent.protocol_version).toBe("2.0");
  });

  it("renders reconsent alert in notification inbox with Review & Sign button", () => {
    document.body.innerHTML = `
      <div id="inbox-loading" style="display:none"></div>
      <div id="inbox-failure" style="display:none"></div>
      <div id="inbox-error-msg"></div>
      <div id="unread-count"></div>
      <div id="inbox-container"></div>
    `;

    state.notifications = [
      {
        id: "notif_reconsent_01",
        channel: "IN_APP",
        message_content:
          "URGENT: Protocol amendment re-consent required for study STUDY-01.",
        is_read: false,
        related_entity_type: "RECONSENT_REQUIRED",
      },
    ];

    renderInbox();

    const container = document.getElementById("inbox-container");
    expect(container.innerHTML).toContain(
      "URGENT: Protocol amendment re-consent required"
    );
    expect(container.innerHTML).toContain("Review &amp; Sign");
  });

  it("validates empty username and password fields on submitReconsentSignature", async () => {
    openReconsentModal();
    state.reconsentForm.username = "";
    await submitReconsentSignature();
    expect(state.reconsentModalError).toContain(
      "Please enter your User ID / Username."
    );

    state.reconsentForm.username = "subject_001";
    await submitReconsentSignature();
    expect(state.reconsentModalError).toContain(
      "Please enter your Security PIN / Password."
    );
  });

  it("executes e-signature, logs 21 CFR Part 11 audit record, and unlocks submission status", async () => {
    openReconsentModal();
    state.reconsentForm.username = "subject_001";
    state.reconsentForm.password = "secret_pin_123"; // pragma: allowlist secret

    await submitReconsentSignature();

    expect(state.pendingReconsent).toBeNull();
    expect(state.consentSigned).toBe(true);
    expect(state.reconsentModalOpen).toBe(false);

    // Verify Part 11 ledger audit block entry
    expect(state.ledgerBlocks.length).toBeGreaterThan(0);
    const auditRecord = state.ledgerBlocks[state.ledgerBlocks.length - 1];
    expect(auditRecord.action).toBe("RECONSENT_EXECUTED");
    expect(auditRecord.details.subject_id).toBe("subject_001");
  });

  it("refuses authenticated re-consent with Nothing was saved when revision, non-zero SHA-256 digest, or attestation tokens are missing", async () => {
    state.session.isDemoMode = false;
    state.session.token = "live-jwt-token"; // pragma: allowlist secret
    state.session.userId = "subject_001";
    state.consentContent = null;
    state.consentComprehensionToken = null;
    state.consentLivenessToken = null;

    const cases = [
      {
        label: "missing digest and attestations",
        pending: {
          id: "req_1",
          study_id: "STUDY-01",
          protocol_version: "2.0",
          consent_revision: "v2.0",
        },
      },
      {
        label: "all-zero placeholder digest",
        pending: {
          id: "req_2",
          study_id: "STUDY-01",
          protocol_version: "2.0",
          consent_revision: "v2.0",
          document_digest_sha256: "0".repeat(64),
          comprehension_attestation_token: "comp-tok",
          liveness_attestation_token: "live-tok",
        },
      },
      {
        label: "missing consent_revision",
        pending: {
          id: "req_3",
          study_id: "STUDY-01",
          protocol_version: "2.0",
          document_digest_sha256:
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", // pragma: allowlist secret
          comprehension_attestation_token: "comp-tok",
          liveness_attestation_token: "live-tok",
        },
      },
      {
        label: "missing attestation tokens",
        pending: {
          id: "req_4",
          study_id: "STUDY-01",
          protocol_version: "2.0",
          consent_revision: "v2.0",
          document_digest_sha256:
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", // pragma: allowlist secret
        },
      },
    ];

    for (const tc of cases) {
      const fetchSpy = vi.fn();
      globalThis.fetch = fetchSpy;
      state.pendingReconsent = tc.pending;
      state.reconsentModalOpen = true;
      state.reconsentModalError = "";
      state.reconsentForm.username = "subject_001";
      state.reconsentForm.password = "ValidPassword123!"; // pragma: allowlist secret
      state.reconsentForm.reason =
        "Protocol Amendment Re-Consent Acknowledgment";

      await submitReconsentSignature();

      expect(fetchSpy, tc.label).not.toHaveBeenCalled();
      expect(state.reconsentModalError, tc.label).toContain(
        "Nothing was saved"
      );
      expect(state.pendingReconsent, tc.label).toEqual(tc.pending);
      expect(state.consentSigned, tc.label).toBe(false);
    }
  });
});
