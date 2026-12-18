import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { encodeChangeReason } from "ui/transport";
import { dispatchApi } from "../src/api/client.js";
import { state } from "../src/stores/state.js";

const EM_DASH_AND_CJK = "IRB approval — 治験審査委員会の承認";
const EM_DASH_AND_CJK_ENCODED =
  "UTF-8''IRB%20approval%20%E2%80%94%20%E6%B2%BB%E9%A8%93%E5%AF%A9%E6%9F%BB%E5%A7%94%E5%93%A1%E4%BC%9A%E3%81%AE%E6%89%BF%E8%AA%8D";

describe("subject-portal dispatchApi shared transport primitives", () => {
  let fetchSpy;

  beforeEach(() => {
    state.session.token = "portal-jwt-token";
    state.session.isOfflineMode = false;
    state.session.isDemoMode = true;
    fetchSpy = vi.spyOn(globalThis, "fetch").mockImplementation(async () => ({
      ok: true,
      status: 200,
      json: async () => ({ status: "ok" }),
    }));
  });

  afterEach(() => {
    fetchSpy.mockRestore();
  });

  it("encodes non-ASCII change_reason once with RFC 8187 on X-Change-Reason", async () => {
    await dispatchApi("epro/sync", {
      method: "POST",
      body: JSON.stringify({ items: [] }),
      change_reason: EM_DASH_AND_CJK,
    });

    expect(fetchSpy).toHaveBeenCalledTimes(1);
    const [, init] = fetchSpy.mock.calls[0];
    expect(init.headers["X-Change-Reason"]).toBe(EM_DASH_AND_CJK_ENCODED);
    expect(init.headers["x-change-reason"]).toBeUndefined();
    expect("change_reason" in init).toBe(false);
    expect(() => new Headers(init.headers)).not.toThrow();
  });

  it("normalizes explicit non-ASCII X-Change-Reason headers without double-encoding pre-encoded values", async () => {
    const degreeNote = "Refrigerated diary note 2°C–8°C";
    const degreeEncoded = encodeChangeReason(degreeNote);

    await dispatchApi("payments/participant/expenses", {
      method: "POST",
      body: JSON.stringify({ amount: 25 }),
      headers: { "x-change-reason": degreeNote },
    });

    await dispatchApi("payments/participant/expenses", {
      method: "POST",
      body: JSON.stringify({ amount: 25 }),
      headers: { "X-Change-Reason": degreeEncoded },
    });

    const [, firstInit] = fetchSpy.mock.calls[0];
    const [, secondInit] = fetchSpy.mock.calls[1];
    expect(firstInit.headers["X-Change-Reason"]).toBe(degreeEncoded);
    expect(firstInit.headers["x-change-reason"]).toBeUndefined();
    expect(secondInit.headers["X-Change-Reason"]).toBe(degreeEncoded);
  });

  it("normalizes ProblemDetails detail and error code onto thrown errors", async () => {
    const warnSpy = vi.spyOn(console, "warn").mockImplementation(() => {});
    fetchSpy.mockResolvedValueOnce({
      ok: false,
      status: 422,
      json: async () => ({
        title: "Unprocessable Entity",
        detail: "Diary timestamp lies outside the protocol window.",
        extensions: { code: "EPRO_WINDOW_CLOSED" },
      }),
    });

    await expect(
      dispatchApi("epro/sync", {
        method: "POST",
        body: JSON.stringify({ items: [] }),
        change_reason: "Late diary upload",
      })
    ).rejects.toMatchObject({
      message: "Diary timestamp lies outside the protocol window.",
      status: 422,
      code: "EPRO_WINDOW_CLOSED",
      isValidationError: true,
    });
    warnSpy.mockRestore();
  });
});
