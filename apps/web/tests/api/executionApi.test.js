import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { executionApi } from "../../src/api/executionApi";
import { ApiError } from "../../src/api/client";

function jsonResponse(status, body, contentType = "application/json") {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": contentType },
  });
}

describe("executionApi.listSubjects (#4828)", () => {
  let fetchSpy;

  beforeEach(() => {
    setActivePinia(createPinia());
    fetchSpy = vi.spyOn(globalThis, "fetch");
  });

  afterEach(() => {
    fetchSpy.mockRestore();
  });

  it("asks the gateway's Execution route for one page of the study's subjects", async () => {
    const page = { items: [], total: 0, limit: 25, offset: 50 };
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, page));

    const result = await executionApi.listSubjects({
      studyId: "CAD-101",
      siteId: "SITE-7",
      limit: 25,
      offset: 50,
    });

    expect(result).toEqual(page);
    const request = fetchSpy.mock.calls[0][0];
    const url = new URL(request.url);
    expect(request.method).toBe("GET");
    expect(url.pathname).toBe("/api/v1/execution/subjects");
    expect(Object.fromEntries(url.searchParams)).toEqual({
      study_id: "CAD-101",
      site_id: "SITE-7",
      limit: "25",
      offset: "50",
    });
  });

  it("forwards partial subject search query q to GET /api/v1/execution/subjects", async () => {
    const page = { items: [], total: 0, limit: 10, offset: 0 };
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, page));

    await executionApi.listSubjects({
      studyId: "CAD-101",
      q: "SUBJ-02",
      limit: 10,
      offset: 0,
    });

    const request = fetchSpy.mock.calls[0][0];
    const url = new URL(request.url);
    expect(Object.fromEntries(url.searchParams)).toEqual({
      study_id: "CAD-101",
      q: "SUBJ-02",
      limit: "10",
      offset: "0",
    });
  });

  it("reads full subject detail by surrogate UUID with id, active_protocol_version, and enrollment_index", async () => {
    const subjectUuid = "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d79";
    const detail = {
      id: subjectUuid,
      subject_id: "SUBJ-01",
      study_id: "CAD-101",
      status: "ACTIVE",
      site_id: "SITE-7",
      active_protocol_version: "3.0",
      enrollment_index: 4,
      treatment_group: null,
      randomization_seed: null,
      investigational_product_id: null,
    };
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, detail));

    const result = await executionApi.getSubjectDetail(subjectUuid);

    expect(result).toEqual(detail);
    const request = fetchSpy.mock.calls[0][0];
    const url = new URL(request.url);
    expect(request.method).toBe("GET");
    expect(url.pathname).toBe(`/api/v1/execution/subjects/${subjectUuid}`);
  });

  it("raises the service's problem detail as an ApiError", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(
        400,
        { title: "Bad Request", detail: "study_id is required." },
        "application/problem+json"
      )
    );

    const error = await executionApi
      .listSubjects({ studyId: "" })
      .catch((e) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(400);
    expect(error.message).toBe("study_id is required.");
  });

  it("reads full subject detail by subject code via GET /api/v1/execution/subjects/{subjectId}", async () => {
    const detail = {
      subject_id: "017-0001",
      study_id: "CAD-101",
      status: "ACTIVE",
      site_id: "017",
      treatment_group: null,
      randomization_seed: null,
      investigational_product_id: null,
    };
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, detail));

    const result = await executionApi.getSubjectDetail("017-0001");

    expect(result).toEqual(detail);
    const request = fetchSpy.mock.calls[0][0];
    const url = new URL(request.url);
    expect(request.method).toBe("GET");
    expect(url.pathname).toBe("/api/v1/execution/subjects/017-0001");
  });

  it("raises a 404 ApiError when GetSubjectDetail finds no matching subject code", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(
        404,
        { title: "Not Found", detail: "Subject 'SUBJ-404' was not found." },
        "application/problem+json"
      )
    );

    const error = await executionApi
      .getSubjectDetail("SUBJ-404")
      .catch((e) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(404);
    expect(error.message).toBe("Subject 'SUBJ-404' was not found.");
  });
});

describe("executionApi site activation", () => {
  let fetchSpy;

  beforeEach(() => {
    setActivePinia(createPinia());
    fetchSpy = vi.spyOn(globalThis, "fetch");
  });

  afterEach(() => {
    fetchSpy.mockRestore();
  });

  it("reads a site's compliance status for the study", async () => {
    const body = {
      study_id: "CAD-101",
      site_id: "SITE 7",
      milestone: "SITE_ACTIVATION",
      is_complete: false,
      missing_documents: ["IRB approval"],
    };
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, body));

    expect(
      await executionApi.getSiteComplianceStatus("SITE 7", "CAD-101")
    ).toEqual(body);

    const request = fetchSpy.mock.calls[0][0];
    const url = new URL(request.url);
    expect(request.method).toBe("GET");
    expect(url.pathname).toBe(
      "/api/v1/execution/sites/SITE%207/compliance-status"
    );
    expect(Object.fromEntries(url.searchParams)).toEqual({
      study_id: "CAD-101",
    });
  });

  it("activates a site with the study in the body and the reason as X-Change-Reason", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(200, { status: "success", message: "ok" })
    );

    await executionApi.activateSite("SITE-7", "CAD-101", "IRB approved.");

    const request = fetchSpy.mock.calls[0][0];
    expect(request.method).toBe("POST");
    expect(new URL(request.url).pathname).toBe(
      "/api/v1/execution/sites/SITE-7/activate"
    );
    expect(request.headers.get("X-Change-Reason")).toBe("IRB approved.");
    expect(await request.json()).toEqual({ study_id: "CAD-101" });
  });

  it("sends a reason with an em dash and CJK encoded instead of failing in fetch (#4895)", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(200, { status: "success", message: "ok" })
    );

    await executionApi.activateSite("SITE-7", "CAD-101", "IRB approved — 承認");

    const request = fetchSpy.mock.calls[0][0];
    expect(request.headers.get("X-Change-Reason")).toBe(
      "UTF-8''IRB%20approved%20%E2%80%94%20%E6%89%BF%E8%AA%8D"
    );
  });

  it("attests site readiness with verified_artifacts in the body and X-Change-Reason header", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(200, {
        status: "success",
        message: "Site SITE-102 readiness attested and activated successfully.",
      })
    );
    const verifiedArtifacts = [
      "IRB_IEC_APPROVAL",
      "INVESTIGATOR_PROTOCOL_SIGNATURE",
      "DELEGATION_QUALIFICATION_LOG",
      "SITE_INITIATION_READINESS",
    ];

    const result = await executionApi.attestSiteReadiness(
      "SITE-102",
      "CAD-101",
      verifiedArtifacts,
      "External regulatory binder verified"
    );

    expect(result).toEqual({
      status: "success",
      message: "Site SITE-102 readiness attested and activated successfully.",
    });
    const request = fetchSpy.mock.calls[0][0];
    expect(request.method).toBe("POST");
    expect(new URL(request.url).pathname).toBe(
      "/api/v1/execution/sites/SITE-102/attest-readiness"
    );
    expect(request.headers.get("X-Change-Reason")).toBe(
      "External regulatory binder verified"
    );
    expect(await request.json()).toEqual({
      study_id: "CAD-101",
      verified_artifacts: verifiedArtifacts,
    });
  });
});

describe("executionApi: adding participants and changing their state", () => {
  let fetchSpy;

  beforeEach(() => {
    setActivePinia(createPinia());
    fetchSpy = vi.spyOn(globalThis, "fetch");
  });

  afterEach(() => {
    fetchSpy.mockRestore();
  });

  async function sent(index = 0) {
    const request = fetchSpy.mock.calls[index][0];
    return {
      method: request.method,
      path: new URL(request.url).pathname,
      reason: request.headers.get("X-Change-Reason"),
      body: await request.clone().json(),
    };
  }

  it("adds a participant with no demographics, and the reason as X-Change-Reason", async () => {
    const created = { id: "s1", subject_id: "017-0009", status: "SCREENING" };
    fetchSpy.mockResolvedValueOnce(jsonResponse(201, created));

    const result = await executionApi.addSubject({
      studyId: "CAD-101",
      subjectCode: "017-0009",
      siteId: "017",
      reason: "Signed pre-screening log — 017",
    });

    expect(result).toEqual(created);
    expect(await sent()).toEqual({
      method: "POST",
      path: "/api/v1/execution/subjects",
      reason: "UTF-8''Signed%20pre-screening%20log%20%E2%80%94%20017",
      body: {
        subject_id: "017-0009",
        study_id: "CAD-101",
        site_id: "017",
        demographics: null,
      },
    });
  });

  it("sends no site when none is given, rather than an empty code Execution would reject", async () => {
    fetchSpy.mockResolvedValueOnce(jsonResponse(201, { id: "s1" }));

    await executionApi.addSubject({
      studyId: "CAD-101",
      subjectCode: "017-0009",
      siteId: "",
      reason: "Referred",
    });

    expect((await sent()).body.site_id).toBeNull();
  });

  it("changes a participant's state by id, with the target as status and the reason as X-Change-Reason", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(200, { id: "s1", status: "WITHDRAWN" })
    );

    await executionApi.changeSubjectState(
      "s1",
      "WITHDRAWN",
      "Consent withdrawn"
    );

    expect(await sent()).toEqual({
      method: "PATCH",
      path: "/api/v1/execution/subjects/s1/state",
      reason: "Consent withdrawn",
      body: { status: "WITHDRAWN", state: null },
    });
  });
});
