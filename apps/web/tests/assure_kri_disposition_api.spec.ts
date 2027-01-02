import { describe, it, expect, afterEach, vi } from "vitest";
import { ApiError } from "../src/api/client";
import {
  assureKriApi,
  formatAssureAccessError,
} from "../src/composables/assureKriApi";
import { assureDispositionApi } from "../src/composables/assureDispositionApi";

const TENANT_ID = "01950000-0000-7000-8000-000000000001";
const STUDY_ID = "01950000-0000-7000-8000-000000000002";
const POLICY_ID = "01950000-0000-7000-8000-000000000011";
const EVAL_ID = "01950000-0000-7000-8000-000000000022";
const CAPA_ID = "01950000-0000-7000-8000-000000000033";

function mockJsonFetch(payload: unknown) {
  return vi.spyOn(globalThis, "fetch").mockImplementation(
    async () =>
      new Response(JSON.stringify(payload), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
  );
}

function getRequestFromCall(call: unknown[]): Request {
  return call[0] as Request;
}

describe("Assure KRI & Release-Disposition OpenAPI Clients", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("wires all 4 KRI GET endpoints with studyKey and optional policyId/evaluationId", async () => {
    const fetchSpy = mockJsonFetch([]);

    await assureKriApi.listPolicies(STUDY_ID);
    await assureKriApi.listMeasureMappings(STUDY_ID, POLICY_ID);
    await assureKriApi.listSignalEvaluations(STUDY_ID, POLICY_ID);
    await assureKriApi.listSignalReviews(EVAL_ID, STUDY_ID);

    expect(fetchSpy).toHaveBeenCalledTimes(4);
    const urls = fetchSpy.mock.calls.map((c) => getRequestFromCall(c).url);
    expect(urls[0]).toContain(
      `/api/v1/assure/kri/policies?studyKey=${STUDY_ID}`
    );
    expect(urls[1]).toContain(
      `/api/v1/assure/kri/mappings?studyKey=${STUDY_ID}&policyId=${POLICY_ID}`
    );
    expect(urls[2]).toContain(
      `/api/v1/assure/kri/evaluations?studyKey=${STUDY_ID}&policyId=${POLICY_ID}`
    );
    expect(urls[3]).toContain(
      `/api/v1/assure/kri/evaluations/${EVAL_ID}/reviews?studyKey=${STUDY_ID}`
    );
  });

  it("wires all 4 KRI POST endpoints with X-Change-Reason and unique Idempotency-Key headers", async () => {
    const fetchSpy = mockJsonFetch({});

    await assureKriApi.createPolicy({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      policyCode: "KRI-PD-01",
      title: "Protocol Deviation Rate",
      measureType: "Proportion",
      denominatorUnit: "Participants",
      groupingLevel: "Site",
      comparisonMethod: "ZScore",
      warningThreshold: 0.05,
      severeThreshold: 0.075,
      minimumAccrualSupport: 5,
      weight: 1,
      reasonForChange: "Register KRI policy",
    });

    await assureKriApi.createMeasureMapping({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      policyId: POLICY_ID,
      mappingCode: "MAP-PD-01",
      inputDomain: "ProtocolDeviations",
      participantIdField: "subject_key",
      groupField: "site_code",
      numeratorExpression: "deviation_count",
      denominatorExpression: "enrolled_count",
      reasonForChange: "Map deviation measure",
    });

    await assureKriApi.evaluateSignals({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      policyId: POLICY_ID,
      snapshotLabel: "Q4-2026",
      observations: [
        {
          participant_key: "SUBJ-001",
          group_code: "Site 104 Boston",
          qualifies: true,
          numerator_contribution: 1,
          denominator_contribution: 10,
        },
      ],
      reasonForChange: "Run Q4 evaluation",
    });

    await assureKriApi.recordSignalReview({
      evaluationId: EVAL_ID,
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      groupCode: "Site 104 Boston",
      decision: "Escalate to CAPA",
      rationale: "Exceeded severe threshold",
      linkedCapaId: CAPA_ID,
      reasonForChange: "Q4 signal review",
    });

    expect(fetchSpy).toHaveBeenCalledTimes(4);
    const reqs = fetchSpy.mock.calls.map((c) => getRequestFromCall(c));
    expect(reqs[0].url).toContain("/api/v1/assure/kri/policies");
    expect(reqs[1].url).toContain("/api/v1/assure/kri/mappings");
    expect(reqs[2].url).toContain("/api/v1/assure/kri/evaluations");
    expect(reqs[3].url).toContain(
      `/api/v1/assure/kri/evaluations/${EVAL_ID}/reviews`
    );

    const idempotencyKeys = new Set<string>();
    for (const req of reqs) {
      expect(req.method).toBe("POST");
      expect(req.headers.get("X-Change-Reason")).toBeTruthy();
      const key = req.headers.get("Idempotency-Key");
      expect(key).toBeTruthy();
      idempotencyKeys.add(key!);
    }
    expect(idempotencyKeys.size).toBe(4);
  });

  it("wires GET and POST /api/v1/assure/release-dispositions with X-Change-Reason, Idempotency-Key, and X-Sig-Token", async () => {
    const fetchSpy = mockJsonFetch([]);

    await assureDispositionApi.listDispositions(STUDY_ID);
    const getReq = getRequestFromCall(fetchSpy.mock.calls[0]);
    expect(getReq.method).toBe("GET");
    expect(getReq.url).toContain(
      `/api/v1/assure/release-dispositions?studyKey=${STUDY_ID}`
    );

    await assureDispositionApi.recordDisposition({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      useRevision: "REL-2026-Q4.1",
      riskLevel: "Medium",
      controlEvidenceSummary: "SDV verified",
      residualRiskRationale: "Residual risk acceptable",
      requiredActivitiesSatisfied: true,
      linkedCapaIds: [CAPA_ID],
      linkedKriEvaluationIds: [EVAL_ID],
      reasonForChange: "QA release sign-off",
      sigToken: "sig-tok-verified-123",
    });

    const postReq = getRequestFromCall(fetchSpy.mock.calls[1]);
    expect(postReq.method).toBe("POST");
    expect(postReq.url).toContain("/api/v1/assure/release-dispositions");
    expect(postReq.headers.get("X-Change-Reason")).toBeTruthy();
    expect(postReq.headers.get("Idempotency-Key")).toMatch(
      /^assure-release-disposition-/
    );
    expect(postReq.headers.get("X-Sig-Token")).toBe("sig-tok-verified-123");
    const parsedBody = await postReq.clone().json();
    expect(parsedBody).toMatchObject({
      use_revision: "REL-2026-Q4.1",
      risk_level: "Medium",
      residual_risk_rationale: "Residual risk acceptable",
      required_activities_satisfied: true,
    });
  });

  it("formats 403 Forbidden errors into plain-language guidance without raw capability tokens", () => {
    const err = new ApiError(
      "Forbidden: missing assure.kri.write capability",
      403,
      null
    );
    const msg = formatAssureAccessError(err, "Fallback");
    expect(msg).not.toContain("assure.kri.write");
    expect(msg.toLowerCase()).toContain("study administrator");
  });
});
