import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import {
  describeQueryError,
  ecrfQueriesApi,
  QUERY_SEPARATION_OF_DUTIES,
  queryErrorCode,
} from "../../src/api/ecrfQueriesApi";
import { ApiError } from "../../src/api/client";

const QUERY = { query_id: "query-a", form_id: "form-a", status: "open" };

function jsonResponse(status, body, contentType = "application/json") {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": contentType },
  });
}

// #5461, ADR-2625: eCRF queries are served by the Execution module on the kernel host, under /api/v1/execution/forms.
describe("ecrfQueriesApi (#5461, ADR-2625)", () => {
  let fetchSpy;

  beforeEach(() => {
    setActivePinia(createPinia());
    fetchSpy = vi.spyOn(globalThis, "fetch");
  });

  afterEach(() => {
    fetchSpy.mockRestore();
  });

  function lastRequest() {
    return fetchSpy.mock.calls.at(-1)[0];
  }

  it("raises a query on a value's revision, with separate reason, routing metadata, and idempotency key", async () => {
    fetchSpy.mockResolvedValueOnce(jsonResponse(201, QUERY));

    const result = await ecrfQueriesApi.raise({
      formId: "form-a",
      observationId: "observation-a",
      revision: 3,
      text: "Please confirm the value",
      queryId: "query-a",
      ownerRole: "site",
      priority: "high",
      reason: "Source medical chart review",
      idempotencyKey: "raise-1",
    });

    expect(result).toEqual(QUERY);
    const request = lastRequest();
    expect(request.method).toBe("POST");
    expect(new URL(request.url).pathname).toBe(
      "/api/v1/execution/forms/form-a/queries"
    );
    expect(request.headers.get("Idempotency-Key")).toBe("raise-1");
    expect(request.headers.get("X-Change-Reason")).toBe(
      "Source medical chart review"
    );
    expect(await request.json()).toEqual({
      observation_id: "observation-a",
      revision: 3,
      text: "Please confirm the value",
      query_id: "query-a",
      owner_role: "site",
      priority: "high",
    });
  });

  it("lists a form's queries and an enrollment's, including bitemporal coordinates", async () => {
    fetchSpy
      .mockResolvedValueOnce(jsonResponse(200, [QUERY]))
      .mockResolvedValueOnce(jsonResponse(200, [QUERY]))
      .mockResolvedValueOnce(jsonResponse(200, [QUERY]));

    expect(await ecrfQueriesApi.listForForm("form-a")).toEqual([QUERY]);
    expect(new URL(lastRequest().url).pathname).toBe(
      "/api/v1/execution/forms/form-a/queries"
    );

    await ecrfQueriesApi.listForForm("form-a", {
      asOf: "2026-08-10T00:00:00Z",
    });
    expect(new URL(lastRequest().url).searchParams.get("as_of")).toBe(
      "2026-08-10T00:00:00Z"
    );

    expect(await ecrfQueriesApi.listForEnrollment("enrollment-a")).toEqual([
      QUERY,
    ]);
    const url = new URL(lastRequest().url);
    expect(url.pathname).toBe("/api/v1/execution/forms/queries");
    expect(url.searchParams.get("enrollment_id")).toBe("enrollment-a");
  });

  it("raises a missing-data query on a blank item by item_id without observation_id", async () => {
    fetchSpy.mockResolvedValueOnce(jsonResponse(201, QUERY));

    await ecrfQueriesApi.raise({
      formId: "form-a",
      observationId: null,
      revision: 0,
      itemId: "DIABP",
      text: "Diastolic BP is missing on source",
      queryId: "query-blank",
      reason: "Missing required baseline value",
      idempotencyKey: "raise-blank-1",
    });

    const request = lastRequest();
    expect(new URL(request.url).pathname).toBe(
      "/api/v1/execution/forms/form-a/queries"
    );
    expect(request.headers.get("X-Change-Reason")).toBe(
      "Missing required baseline value"
    );
    expect(await request.json()).toEqual({
      observation_id: null,
      revision: 0,
      item_id: "DIABP",
      text: "Diastolic BP is missing on source",
      query_id: "query-blank",
    });
  });

  it("lists study-wide queries with status, owner, origin, priority, escalated, site, participant, value_changed, and bitemporal filters", async () => {
    fetchSpy.mockResolvedValueOnce(jsonResponse(200, [QUERY]));

    expect(
      await ecrfQueriesApi.listForStudy("study-1", {
        status: "open",
        owner: "site",
        origin: "manual",
        priority: "high",
        escalated: true,
        site: "017",
        participant: "017-0001",
        valueChanged: true,
        validAt: "2026-08-18T00:00:00Z",
        knownAt: "2026-08-19T00:00:00Z",
      })
    ).toEqual([QUERY]);

    const url = new URL(lastRequest().url);
    expect(url.pathname).toBe("/api/v1/execution/forms/queries");
    expect(Object.fromEntries(url.searchParams)).toEqual({
      study_id: "study-1",
      status: "open",
      owner: "site",
      origin: "manual",
      priority: "high",
      escalated: "true",
      site: "017",
      participant: "017-0001",
      value_changed: "true",
      valid_at: "2026-08-18T00:00:00Z",
      known_at: "2026-08-19T00:00:00Z",
    });
  });

  it.each([
    ["answer", { text: "Confirmed" }],
    ["reopen", { text: "Still differs from source" }],
  ])(
    "sends %s with its text and separate X-Change-Reason",
    async (action, body) => {
      fetchSpy.mockResolvedValueOnce(jsonResponse(200, QUERY));

      await ecrfQueriesApi.transition(action, {
        formId: "form-a",
        queryId: "query-a",
        text: body.text,
        reason: "Signed source review",
        idempotencyKey: `${action}-1`,
      });

      const request = lastRequest();
      expect(new URL(request.url).pathname).toBe(
        `/api/v1/execution/forms/form-a/queries/query-a/${action}`
      );
      expect(request.headers.get("Idempotency-Key")).toBe(`${action}-1`);
      expect(request.headers.get("X-Change-Reason")).toBe(
        "Signed source review"
      );
      expect(await request.json()).toEqual(body);
    }
  );

  it.each(["close", "cancel"])(
    "sends %s with no body when no distinct note is given and encodes X-Change-Reason",
    async (action) => {
      fetchSpy.mockResolvedValueOnce(jsonResponse(200, QUERY));

      await ecrfQueriesApi.transition(action, {
        formId: "form-a",
        queryId: "query-a",
        text: "Answer accepted — thanks",
        reason: "Answer accepted — thanks",
        idempotencyKey: `${action}-1`,
      });

      const request = lastRequest();
      expect(new URL(request.url).pathname).toBe(
        `/api/v1/execution/forms/form-a/queries/query-a/${action}`
      );
      // Encoded per ADR-2495, so a typographic dash reaches the audit trail as typed.
      expect(request.headers.get("X-Change-Reason")).toBe(
        "UTF-8''Answer%20accepted%20%E2%80%94%20thanks"
      );
      expect(await request.text()).toBe("");
    }
  );

  it.each(["close", "cancel"])(
    "sends %s with JSON note body when text is distinct from X-Change-Reason",
    async (action) => {
      fetchSpy.mockResolvedValueOnce(jsonResponse(200, QUERY));

      await ecrfQueriesApi.transition(action, {
        formId: "form-a",
        queryId: "query-a",
        text: "Accepted corrected systolic value",
        reason: "SDV completed against flowsheet",
        idempotencyKey: `${action}-distinct`,
      });

      const request = lastRequest();
      expect(request.headers.get("X-Change-Reason")).toBe(
        "SDV completed against flowsheet"
      );
      expect(await request.json()).toEqual({
        text: "Accepted corrected systolic value",
      });
    }
  );

  it("raises the module's problem as an ApiError with its code", async () => {
    fetchSpy.mockResolvedValueOnce(
      jsonResponse(
        409,
        {
          title: "Invalid transition",
          detail: "The query is closed.",
          code: "M.Execution.Query.InvalidTransition",
        },
        "application/problem+json"
      )
    );

    const error = await ecrfQueriesApi
      .transition("close", {
        formId: "form-a",
        queryId: "query-a",
        reason: "Done",
        idempotencyKey: "close-2",
      })
      .catch((e) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(409);
    expect(queryErrorCode(error)).toBe("M.Execution.Query.InvalidTransition");
    expect(describeQueryError(error)).toContain("Someone changed this query");
  });

  it.each([
    [
      409,
      "M.Execution.Query.RevisionStale",
      "The value changed since you loaded the form",
    ],
    [
      409,
      QUERY_SEPARATION_OF_DUTIES,
      "another monitor or data manager must review and close it",
    ],
    [404, "M.Execution.Query.ObservationUnknown", "not on this form"],
    [423, "K.Assertion.Locked", "locked"],
    [403, "K.Authorization.Denied", "not allowed"],
  ])("describes a %s %s for the user", (status, code, text) => {
    expect(
      describeQueryError(new ApiError("Refused", status, null, { code }))
    ).toContain(text);
  });

  it("falls back to the server's message", () => {
    expect(describeQueryError(new ApiError("Gateway timeout", 504))).toBe(
      "Gateway timeout"
    );
  });

  it("reassigns a query, lists scoped aging digests, runs manual SLA escalation, and forwards assignee filters", async () => {
    fetchSpy
      .mockResolvedValueOnce(
        jsonResponse(200, { ...QUERY, assignee: "crc.bob" })
      )
      .mockResolvedValueOnce(jsonResponse(200, []))
      .mockResolvedValueOnce(
        jsonResponse(200, { escalated_queries: 1, digests: [] })
      )
      .mockResolvedValueOnce(jsonResponse(200, [QUERY]))
      .mockResolvedValueOnce(jsonResponse(200, QUERY));

    await ecrfQueriesApi.reassign({
      formId: "form-a",
      queryId: "query-a",
      assignee: "crc.bob",
      ownerRole: "site",
      note: "Handed off to evening shift",
      reason: "Coordinator shift handoff",
      idempotencyKey: "reassign-1",
    });
    const reassignReq = lastRequest();
    expect(new URL(reassignReq.url).pathname).toBe(
      "/api/v1/execution/forms/form-a/queries/query-a/reassign"
    );
    expect(reassignReq.headers.get("Idempotency-Key")).toBe("reassign-1");
    expect(reassignReq.headers.get("X-Change-Reason")).toBe(
      "Coordinator shift handoff"
    );
    expect(await reassignReq.json()).toEqual({
      assignee: "crc.bob",
      owner_role: "site",
      text: "Handed off to evening shift",
    });

    await ecrfQueriesApi.listDigests("study-1", {
      site: "017",
      recipientRole: "site_investigator",
    });
    const digestsUrl = new URL(lastRequest().url);
    expect(digestsUrl.pathname).toBe("/api/v1/execution/forms/queries/digests");
    expect(Object.fromEntries(digestsUrl.searchParams)).toEqual({
      study_id: "study-1",
      site: "017",
      recipient_role: "site_investigator",
    });

    await ecrfQueriesApi.escalate({
      studyId: "study-1",
      reason: "Daily 14-day SLA check",
      idempotencyKey: "esc-1",
    });
    const escReq = lastRequest();
    const escUrl = new URL(escReq.url);
    expect(escUrl.pathname).toBe("/api/v1/execution/forms/queries/escalate");
    expect(escUrl.searchParams.get("study_id")).toBe("study-1");
    expect(escReq.headers.get("Idempotency-Key")).toBe("esc-1");
    expect(escReq.headers.get("X-Change-Reason")).toBe(
      "Daily 14-day SLA check"
    );

    await ecrfQueriesApi.listForStudy("study-1", { assignee: "crc.bob" });
    expect(new URL(lastRequest().url).searchParams.get("assignee")).toBe(
      "crc.bob"
    );

    await ecrfQueriesApi.transition("answer", {
      formId: "form-a",
      queryId: "query-a",
      text: "Confirmed",
      assignee: "cra.lead",
      reason: "Site review",
      idempotencyKey: "ans-assign-1",
    });
    expect(await lastRequest().json()).toEqual({
      text: "Confirmed",
      assignee: "cra.lead",
    });

    expect(
      describeQueryError(
        new ApiError("Expired", 403, null, { code: "K.Subscription.Expired" })
      )
    ).toContain("Capture subscription");
  });
});

describe("MSW demo RBAC & reset alignment for query SLA digests, escalation, and reassignment", () => {
  it("enforces QUERY_MANAGE_ROLES on /queries/escalate & /reassign, scopes aging digests by site persona, evaluates query can-i capabilities, and resets queryDigests on store.reset()", async () => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    const { setupMockServer } = await import("ui/testing");
    const { installAuthorizedFetch } =
      await import("../../src/api/authorization.js");
    const { createWebDemoStore } = await import("../../src/mocks/demoStore.js");
    const { buildWebGatewayHandlers } =
      await import("../../src/mocks/handlers.js");
    const { useAuthStore } = await import("../../src/stores/auth.js");

    setActivePinia(createPinia());
    const store = createWebDemoStore();
    const baselineEscalatedCount =
      store.listQueryDigests({}).find((d) => d.scope_key === "study")
        ?.escalated_count ?? 0;
    store.reset();
    const server = setupMockServer(
      ...buildWebGatewayHandlers({ forceDemo: true, store })
    );
    server.listen({ onUnhandledRequest: "error" });
    installAuthorizedFetch(globalThis);
    const origin = window.location.origin;

    try {
      const authStore = useAuthStore();
      authStore.startDemoSession("site_crc");

      // Site CRC cannot manually escalate study queries or reassign queries (403),
      // sees only SITE-101 digests & queries (study-wide and SITE-102 hidden),
      // and holds execution.query.answer but not execution.query.manage.
      const crcEscalateRes = await fetch(
        `${origin}/api/v1/execution/forms/queries/escalate?study_id=00000000-0000-0000-0000-000000000001`, // deid-ignore
        {
          method: "POST",
          headers: { "X-Change-Reason": "CRC attempted SLA sweep" },
        }
      );
      expect(crcEscalateRes.status).toBe(403);

      const crcReassignRes = await fetch(
        `${origin}/api/v1/execution/forms/00000000-0000-0000-0000-000000002001/queries/00000000-0000-0000-0000-000000003001/reassign`, // deid-ignore
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-Change-Reason": "CRC attempted reassign",
          },
          body: JSON.stringify({ assignee: "crc.bob" }),
        }
      );
      expect(crcReassignRes.status).toBe(403);

      const crcCanAnswer = await (
        await fetch(
          `${origin}/api/v1/kernel/authorization/can-i?action=execution.query.answer`
        )
      ).json();
      expect(crcCanAnswer.permitted).toBe(true);
      const crcCanManage = await (
        await fetch(
          `${origin}/api/v1/kernel/authorization/can-i?action=execution.query.manage`
        )
      ).json();
      expect(crcCanManage.permitted).toBe(false);

      const crcDigests = await (
        await fetch(`${origin}/api/v1/execution/forms/queries/digests`)
      ).json();
      expect(crcDigests.length).toBeGreaterThan(0);
      expect(
        crcDigests.every(
          (d) => d.scope_key !== "study" && d.site_code === "SITE-101"
        )
      ).toBe(true);

      const crcQueries = await (
        await fetch(`${origin}/api/v1/execution/forms/queries`)
      ).json();
      expect(crcQueries.every((q) => q.site_code === "SITE-101")).toBe(true);

      // CRA Monitor (assigned to SITE-101 in demo-fixtures) holds QUERY_MANAGE_ROLES:
      // can run manual SLA check, reassign queries, pass can-i execution.query.manage,
      // and receives SITE-101 digests while Data Manager (study-wide) also receives scope_key === "study".
      authStore.switchPersona("cra_monitor");

      const craCanManage = await (
        await fetch(
          `${origin}/api/v1/kernel/authorization/can-i?action=execution.query.manage`
        )
      ).json();
      expect(craCanManage.permitted).toBe(true);

      const craEscalateRes = await fetch(
        `${origin}/api/v1/execution/forms/queries/escalate?study_id=00000000-0000-0000-0000-000000000001`, // deid-ignore
        {
          method: "POST",
          headers: { "X-Change-Reason": "CRA scheduled SLA sweep" },
        }
      );
      expect(craEscalateRes.status).toBe(200);
      const craEscalatePayload = await craEscalateRes.json();
      expect(
        craEscalatePayload.digests.every((d) => d.site_code === "SITE-101")
      ).toBe(true);

      authStore.switchPersona("data_manager");
      const dmDigests = await (
        await fetch(`${origin}/api/v1/execution/forms/queries/digests`)
      ).json();
      expect(dmDigests.some((d) => d.scope_key === "study")).toBe(true);

      const craReassignRes = await fetch(
        `${origin}/api/v1/execution/forms/00000000-0000-0000-0000-000000002001/queries/00000000-0000-0000-0000-000000003001/reassign`, // deid-ignore
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-Change-Reason": "CRA reassigned coordinator",
          },
          body: JSON.stringify({ assignee: "crc.nightshift" }),
        }
      );
      expect(craReassignRes.status).toBe(200);
      expect((await craReassignRes.json()).assignee).toBe("crc.nightshift");

      // Mutate a raised query into overdue state, regenerate digests, then verify store.reset() clears stale digests.
      const raised = store.raiseQuery(
        "00000000-0000-0000-0000-000000002001", // deid-ignore
        {
          query_id: "00000000-0000-0000-0000-000000003099", // deid-ignore
          item_id: "item-hr",
          text: "Check HR",
          priority: "high",
        },
        "Raised before reset"
      );
      expect(raised.query_id).toBe("00000000-0000-0000-0000-000000003099"); // deid-ignore
      store.escalateStudyQueries(
        "00000000-0000-0000-0000-000000000001", // deid-ignore
        "Pre-reset sweep"
      );
      store.reset();
      const postResetQueries = store.listEnrollmentQueries({});
      expect(
        postResetQueries.find((q) => q.assignee === "crc.nightshift")
      ).toBeUndefined();
      expect(
        postResetQueries.find(
          (q) => q.query_id === "00000000-0000-0000-0000-000000003099" // deid-ignore
        )
      ).toBeUndefined();
      const postResetDigests = store.listQueryDigests({});
      expect(
        postResetDigests.find((d) => d.scope_key === "study")?.escalated_count
      ).toBe(baselineEscalatedCount);
    } finally {
      server.close();
      vi.unstubAllEnvs();
    }
  });
});
