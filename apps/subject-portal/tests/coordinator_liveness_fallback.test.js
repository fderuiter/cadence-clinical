import { beforeEach, describe, expect, it, vi } from "vitest";
import * as apiClient from "../src/api/client.js";
import { claimCoordinatorLivenessFallback } from "../src/features/consent.js";
import {
  hydrateParticipantContextFromEdge,
  resolveLiveParticipantScope,
} from "../src/features/participant-scope.js";
import { state } from "../src/stores/state.js";

const TENANT_ID = "01950000-0000-7000-8000-000000000001";
const STUDY_A = "01950000-0000-7000-8000-000000000010";
const SITE_A = "01950000-0000-7000-8000-000000000011";
const STUDY_B = "01950000-0000-7000-8000-000000000020";
const SITE_B = "01950000-0000-7000-8000-000000000021";
const PARTICIPANT_ID = "01950000-0000-7000-8000-000000000099";

describe("Subject Portal: paired study_assignments & one-tap coordinator liveness claim", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
    state.session.token = "live-oidc-token";
    state.session.isDemoMode = false;
    state.session.isOfflineMode = false;
    state.session.tenantId = null;
    state.session.studyId = null;
    state.session.siteId = null;
    state.session.userId = PARTICIPANT_ID;
    state.consentContent = null;
    state.consentPassed = true;
    state.livenessVerified = false;
    state.consentLivenessToken = null;
    state.consentLivenessExpiresAt = null;
    document.body.innerHTML = `
      <div id="consent-loading"></div>
      <div id="consent-content-wrapper"></div>
      <h2 id="consent-template-title"></h2>
      <div id="consent-metadata-display"></div>
      <div id="consent-clauses-container"></div>
      <div id="consent-questions-container"></div>
      <div id="consent-comprehension-card"></div>
      <div id="consent-liveness-card"></div>
      <div id="consent-signature-card"></div>
      <div id="consent-signed-card"></div>
      <div id="consent-sign-readiness-hint"></div>
      <button id="btn-claim-coordinator-liveness" type="button">Check for Coordinator Verification</button>
      <div id="liveness-coordinator-status" style="display:none"></div>
      <button id="btn-trigger-consent-sign" type="button" disabled>Sign</button>
    `;
  });

  it("pairs (study_id, site_id) atomically from study_assignments and never cross-pairs sites across studies", async () => {
    state.session.studyId = STUDY_B;
    const dispatchApi = vi.fn().mockResolvedValue({
      tenant_id: TENANT_ID,
      participant_id: PARTICIPANT_ID,
      assigned_studies: [STUDY_A, STUDY_B],
      assigned_sites: [SITE_A, SITE_B],
      study_assignments: [
        { study_id: STUDY_A, site_id: SITE_A },
        { study_id: STUDY_B, site_id: SITE_B },
      ],
    });

    await hydrateParticipantContextFromEdge(dispatchApi);

    expect(state.session.tenantId).toBe(TENANT_ID);
    expect(state.session.studyId).toBe(STUDY_B);
    expect(state.session.siteId).toBe(SITE_B);
  });

  it("does not cross-pair a site from Study B when matched Study A has site_id: null, and emits actionable enrollment guidance", async () => {
    state.session.studyId = STUDY_A;
    const dispatchApi = vi.fn().mockResolvedValue({
      tenant_id: TENANT_ID,
      participant_id: PARTICIPANT_ID,
      assigned_studies: [STUDY_A, STUDY_B],
      assigned_sites: [SITE_B],
      study_assignments: [
        { study_id: STUDY_A, site_id: null },
        { study_id: STUDY_B, site_id: SITE_B },
      ],
    });

    await hydrateParticipantContextFromEdge(dispatchApi);
    expect(state.session.siteId).toBeNull();

    const scope = resolveLiveParticipantScope({ requireSite: true });
    expect(scope.ok).toBe(false);
    expect(scope.message).toContain("Study scope is incomplete");
    expect(scope.message).toContain("clinical site");
  });

  it("claims a coordinator fallback token (anti_spoof_score: 0), keeps it in memory only, displays IANA expiry, and unlocks signing", async () => {
    state.session.tenantId = TENANT_ID;
    state.session.studyId = STUDY_A;
    state.session.siteId = SITE_A;

    const expiresAt = new Date(Date.now() + 15 * 60 * 1000).toISOString();
    const fakeJwt = "eyJhbGciOiJIUzI1NiJ9.coordinator_fallback_claim.sig";
    vi.spyOn(apiClient, "isAuthenticatedSession").mockReturnValue(true);
    const dispatchSpy = vi.spyOn(apiClient, "dispatchApi").mockResolvedValue({
      liveness_token: fakeJwt,
      is_live: true,
      anti_spoof_score: 0,
      expires_at: expiresAt,
      status: "VERIFIED",
      mode: "coordinator_fallback",
    });

    const claimed = await claimCoordinatorLivenessFallback();

    expect(claimed).toBe(true);
    expect(dispatchSpy).toHaveBeenCalledWith(
      `api/v1/participant/studies/${STUDY_A}/consent/liveness/coordinator-fallback/claim`,
      expect.objectContaining({ method: "POST" })
    );
    expect(state.livenessVerified).toBe(true);
    expect(state.consentLivenessToken).toBe(fakeJwt);
    // Token must never be persisted to localStorage
    expect(JSON.stringify(localStorage)).not.toContain(fakeJwt);

    const statusEl = document.getElementById("liveness-coordinator-status");
    expect(statusEl.style.display).toBe("block");
    expect(statusEl.getAttribute("role")).toBe("status");
    expect(statusEl.getAttribute("aria-live")).toBe("polite");
    expect(statusEl.textContent).toContain("Coordinator verification ready");
    expect(statusEl.textContent).toContain("Continue to Step 4 to sign.");
    expect(statusEl.textContent).not.toContain(fakeJwt);

    const btnSign = document.getElementById("btn-trigger-consent-sign");
    expect(btnSign.disabled).toBe(false);
  });

  it("shows clear alert status when no coordinator fallback is staged (404)", async () => {
    state.session.tenantId = TENANT_ID;
    state.session.studyId = STUDY_A;
    state.session.siteId = SITE_A;

    vi.spyOn(apiClient, "isAuthenticatedSession").mockReturnValue(true);
    const notFoundErr = Object.assign(new Error("Not found"), {
      status: 404,
      code: "BEACON.LIVENESS_FALLBACK_NOT_FOUND",
    });
    vi.spyOn(apiClient, "dispatchApi").mockRejectedValue(notFoundErr);

    const claimed = await claimCoordinatorLivenessFallback();

    expect(claimed).toBe(false);
    expect(state.livenessVerified).toBe(false);
    const statusEl = document.getElementById("liveness-coordinator-status");
    expect(statusEl.getAttribute("role")).toBe("alert");
    expect(statusEl.textContent).toContain("No verification waiting yet");
  });
});
