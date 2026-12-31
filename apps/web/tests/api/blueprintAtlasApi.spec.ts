import { afterEach, describe, expect, it, vi } from "vitest";
import { blueprintApi } from "../../src/api/blueprintApi";
import {
  ATLAS_GREENLIGHT_CERTIFY_ACTION,
  ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasDoaSignatureAction,
  buildAtlasGreenlightCertifySignatureAction,
  buildAtlasMonitoringReportSignatureAction,
} from "../../src/api/atlasApi";

const TENANT_ID = "11111111-1111-4111-8111-111111111111";
const STUDY_ID = "22222222-2222-4222-8222-222222222222";
const SITE_ID = "33333333-3333-4333-8333-333333333333";
const VISIT_ID = "44444444-4444-4444-8444-444444444444";
const DOC_ID = "55555555-5555-4555-8555-555555555555";

function stubFetchJson(payload: unknown = { ok: true }) {
  return vi.spyOn(globalThis, "fetch").mockImplementation(
    async () =>
      new Response(JSON.stringify(payload), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
  );
}

function capturedRequest(
  fetchSpy: ReturnType<typeof stubFetchJson>,
  index: number
) {
  const req = fetchSpy.mock.calls[index]?.[0] as Request;
  return {
    method: req.method,
    url: req.url,
    headers: req.headers,
  };
}

describe("blueprintApi (4 Platform Blueprint OpenAPI operations)", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("wires compileProtocol and listCompilations with governance headers and version filter", async () => {
    const fetchSpy = stubFetchJson([]);

    await blueprintApi.compileProtocol({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      protocolVersion: "1.0",
      usdmCanonicalJson: '{"usdmVersion":"4.0"}',
      scheduleOfActivities: ["Screening"],
      editCheckRuleIds: ["EC-1"],
      reasonForChange: "Initial USDM compile",
      idempotencyKey: "idem-bp-1",
    });

    const postReq = capturedRequest(fetchSpy, 0);
    expect(postReq.method).toBe("POST");
    expect(postReq.url).toContain("/api/v1/blueprint/compilations");
    expect(postReq.headers.get("X-Change-Reason")).toBe("Initial USDM compile");
    expect(postReq.headers.get("Idempotency-Key")).toBe("idem-bp-1");

    await blueprintApi.listCompilations(STUDY_ID, "1.0");
    const getReq = capturedRequest(fetchSpy, 1);
    expect(getReq.method).toBe("GET");
    expect(getReq.url).toContain(
      `/api/v1/blueprint/compilations?studyKey=${STUDY_ID}&protocolVersion=1.0`
    );
  });

  it("wires analyzeAmendmentImpact and listAmendmentImpacts with governance headers", async () => {
    const fetchSpy = stubFetchJson([]);

    await blueprintApi.analyzeAmendmentImpact({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      baselineVersion: "1.0",
      targetVersion: "2.0",
      baselineVisits: ["V1"],
      targetVisits: ["V1", "V2"],
      baselineForms: ["DM"],
      targetForms: ["DM", "VS"],
      baselineEditChecks: [],
      targetEditChecks: [],
      regressionCases: [],
      reasonForChange: "Dry-run amendment v2",
      idempotencyKey: "idem-bp-2",
    });

    const postReq = capturedRequest(fetchSpy, 0);
    expect(postReq.method).toBe("POST");
    expect(postReq.url).toContain("/api/v1/blueprint/amendments/impact");
    expect(postReq.headers.get("X-Change-Reason")).toBe("Dry-run amendment v2");
    expect(postReq.headers.get("Idempotency-Key")).toBe("idem-bp-2");

    await blueprintApi.listAmendmentImpacts(STUDY_ID);
    const getReq = capturedRequest(fetchSpy, 1);
    expect(getReq.method).toBe("GET");
    expect(getReq.url).toContain(
      `/api/v1/blueprint/amendments/impact?studyKey=${STUDY_ID}`
    );
  });
});

describe("atlasApi (18 Platform Atlas OpenAPI operations)", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("builds record-bound DoA signature actions matching AtlasDelegationEndpoints.BuildDoaSignatureAction", () => {
    expect(
      buildAtlasDoaSignatureAction(
        "grant",
        STUDY_ID,
        SITE_ID,
        "crc_jane",
        "CRF_DATA_ENTRY",
        "cohort-a"
      )
    ).toBe(
      `atlas.delegation.grant:${STUDY_ID}:${SITE_ID}:crc_jane:crf_data_entry:cohort-a`
    );
    expect(
      buildAtlasDoaSignatureAction(
        "revoke",
        STUDY_ID,
        SITE_ID,
        "crc_jane",
        "CRF_DATA_ENTRY",
        null
      )
    ).toBe(
      `atlas.delegation.revoke:${STUDY_ID}:${SITE_ID}:crc_jane:crf_data_entry:`
    );
    // The server formats GUIDs in lower case, so a pasted upper-case UUID must produce the same signed action.
    expect(
      buildAtlasDoaSignatureAction(
        "grant",
        "AAAAAAAA-BBBB-4CCC-8DDD-EEEEEEEEEEEE",
        " FFFFFFFF-0000-4AAA-8BBB-CCCCCCCCCCCC ",
        "crc_jane",
        "CRF_DATA_ENTRY",
        null
      )
    ).toBe(
      "atlas.delegation.grant:aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee:ffffffff-0000-4aaa-8bbb-cccccccccccc:crc_jane:crf_data_entry:"
    );
    expect(ATLAS_GREENLIGHT_CERTIFY_ACTION).toBe(
      "/api/v1/atlas/startup/greenlight/certify"
    );
    expect(ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION).toBe(
      "atlas.greenlight.certify"
    );
    expect(
      buildAtlasGreenlightCertifySignatureAction(
        "AAAAAAAA-BBBB-4CCC-8DDD-EEEEEEEEEEEE",
        " FFFFFFFF-0000-4AAA-8BBB-CCCCCCCCCCCC ",
        " v2-rev-token "
      )
    ).toBe(
      "atlas.greenlight.certify:aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee:ffffffff-0000-4aaa-8bbb-cccccccccccc:v2-rev-token"
    );
    expect(ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION).toBe(
      "atlas.monitoring.report.file"
    );
    expect(buildAtlasMonitoringReportSignatureAction(VISIT_ID)).toBe(
      `atlas.monitoring.report.file:${VISIT_ID}`
    );
    expect(buildAtlasMonitoringReportSignatureAction(VISIT_ID, null)).toBe(
      `atlas.monitoring.report.file:${VISIT_ID}`
    );
    expect(buildAtlasMonitoringReportSignatureAction(VISIT_ID, 0)).toBe(
      `atlas.monitoring.report.file:${VISIT_ID}`
    );
    expect(buildAtlasMonitoringReportSignatureAction(VISIT_ID, -1)).toBe(
      `atlas.monitoring.report.file:${VISIT_ID}`
    );
    expect(
      buildAtlasMonitoringReportSignatureAction(
        " 44444444-4444-4444-8444-444444444444 ",
        3
      )
    ).toBe(
      "atlas.monitoring.report.file:44444444-4444-4444-8444-444444444444:v3"
    );
    expect(
      buildAtlasMonitoringReportSignatureAction(
        "AAAAAAAA-BBBB-4CCC-8DDD-EEEEEEEEEEEE",
        2
      )
    ).toBe(
      "atlas.monitoring.report.file:aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee:v2"
    );
  });

  it("invokes all 18 Atlas endpoints with required governance and signature headers", async () => {
    const fetchSpy = stubFetchJson([]);

    const baseGreenlight = {
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      countryCode: "us",
      regulatoryApproved: true,
      contractExecuted: true,
      essentialDocumentsFiled: true,
      staffDelegated: true,
      trainingComplete: true,
      supplyReady: true,
      reasonForChange: "Verify startup readiness",
      idempotencyKey: "idem-gl",
    };

    await atlasApi.evaluateSiteGreenlight(baseGreenlight);
    await atlasApi.certifySiteGreenlight({
      ...baseGreenlight,
      expectedReadinessRevision: "v1-rev-test",
      sigToken: "sig-gl-123",
    });
    expect(capturedRequest(fetchSpy, 1).headers.get("If-Match")).toBe(
      '"v1-rev-test"'
    );
    await atlasApi.getSiteGreenlight(STUDY_ID, SITE_ID);

    const doaInput = {
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      assigneeActorId: "crc_01",
      capability: "CRF_DATA_ENTRY",
      signerDisplayName: "Dr. PI",
      signingIntent: "APPROVAL",
      reasonForChange: "Delegate eCRF entry",
      sigToken: "sig-doa-456",
      idempotencyKey: "idem-doa",
    };
    await atlasApi.grantDelegation(doaInput);
    await atlasApi.revokeDelegation(doaInput);
    await atlasApi.listDelegations(STUDY_ID, SITE_ID);

    await atlasApi.scheduleMonitoringVisit({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      visitType: "IMV",
      monitorActorId: "cra_01",
      scheduledDateUtc: "2026-12-20T09:00:00Z",
      reasonForChange: "Schedule IMV",
      idempotencyKey: "idem-mon-1",
    });
    await atlasApi.fileMonitoringReport({
      visitId: VISIT_ID,
      findings: ["MINOR: Missing date"],
      reasonForChange: "File IMV report",
      sigToken: "sig-mon-report-1",
      idempotencyKey: "idem-mon-2",
    });
    await atlasApi.listMonitoringVisits(STUDY_ID, SITE_ID);

    await atlasApi.fileEssentialDocument({
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      tmfZoneCode: "05.02.02",
      title: "FDA 1572",
      fileName: "1572.pdf",
      contentType: "application/pdf",
      contentBase64: "ZGF0YQ==",
      reasonForChange: "File signed 1572",
      idempotencyKey: "idem-doc",
    });
    await atlasApi.getEssentialDocument(DOC_ID);
    await atlasApi.listEssentialDocuments(STUDY_ID, SITE_ID);
    await atlasApi.getDocumentCompleteness(STUDY_ID, {
      siteKey: SITE_ID,
      expectedArtifactCodes: ["05.02.02", "05.02.03"],
    });
    await atlasApi.getDocumentSignatureEvidence(DOC_ID);

    await atlasApi.postEtmfCompletenessWebhook({
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      milestone: "SITE_ACTIVATION",
      isComplete: true,
      reasonForChange: "Webhook completeness update",
      idempotencyKey: "idem-wh-1",
    });
    await atlasApi.postEtmfCompletenessBatchWebhook({
      studyKey: STUDY_ID,
      milestone: "SITE_ACTIVATION",
      sites: [{ site_key: SITE_ID, is_complete: true }],
      reasonForChange: "Batch webhook update",
      idempotencyKey: "idem-wh-2",
    });

    await atlasApi.activateSite({
      siteId: SITE_ID,
      studyId: STUDY_ID,
      reasonForChange: "Activate compliant site",
      idempotencyKey: "idem-act",
      sigToken: "sig-act-789",
    });
    await atlasApi.getSiteComplianceStatus(SITE_ID, { studyId: STUDY_ID });

    expect(fetchSpy).toHaveBeenCalledTimes(18);
    const certifyReq = capturedRequest(fetchSpy, 1);
    expect(certifyReq.url).toContain(
      "/api/v1/atlas/startup/greenlight/certify"
    );
    expect(certifyReq.headers.get("X-Change-Reason")).toBe(
      "Verify startup readiness"
    );
    expect(certifyReq.headers.get("Idempotency-Key")).toBe("idem-gl");
    expect(certifyReq.headers.get("X-Sig-Token")).toBe("sig-gl-123");

    const doaGrantReq = capturedRequest(fetchSpy, 3);
    expect(doaGrantReq.url).toContain("/api/v1/atlas/delegation/grant");
    expect(doaGrantReq.headers.get("X-Sig-Token")).toBe("sig-doa-456");
  });
});
