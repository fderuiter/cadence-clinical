import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import * as mockGatewayModule from "../mockGateway.js";
import {
  isGatewayApiCall,
  validateGatewayRequest,
  isWhitelistedSubjectRoute,
  isPathSignatureGated,
  normalizeMswBasePath,
  normalizeMockBasePath,
  http,
  HttpResponse,
  passthrough,
  isPassthroughResponse,
  getResponse,
  installMockFetchRouter,
  setupMockServer,
  createMockGatewayStarter,
  evaluateDemoBoundaryRequest,
} from "../mockGateway.js";
import { generateGatewaySignature } from "../signing.js";
import * as uiRoot from "../index.js";

// A per-test secret: the simulator ships none of its own (#5335).
const TEST_GATEWAY_SECRET = "mock-gateway-unit-test-secret"; // pragma: allowlist secret

describe("Mock Gateway Simulator Unit Tests", () => {
  let consoleSpy;

  beforeEach(() => {
    consoleSpy = vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    consoleSpy.mockRestore();
  });

  describe("Path Prefix Validation and Stripping", () => {
    it("should accept valid service path prefixes and strip them", async () => {
      const req = new Request(
        "http://localhost:8000/designer/studies/STUDY-01",
        {
          method: "GET",
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(true);
      expect(result.strippedPath).toBe("studies/STUDY-01");
    });

    it("should reject invalid path prefixes and log console error", async () => {
      const req = new Request(
        "http://localhost:8000/invalid-service/endpoint",
        {
          method: "GET",
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(false);
      expect(result.status).toBe(400);
      expect(result.body.error).toBe("INVALID_PATH_PREFIX");
      expect(consoleSpy).toHaveBeenCalledWith(
        expect.stringContaining("Invalid path prefix intercepted")
      );
    });
  });

  describe("Subject Role Administrative Access Enforcement", () => {
    it("should allow whitelisted Subject routes for Subject principal", async () => {
      const req = new Request(
        "http://localhost:8000/api/v1/interop/assignments/subject/sub-001",
        {
          method: "GET",
          headers: {
            "X-User-Roles": "Subject",
            "X-User-Id": "sub-001",
          },
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(true);
    });

    it("should block unwhitelisted administrative routes for Subject principal with 403 Forbidden", async () => {
      const req = new Request("http://localhost:8000/api/v1/studies", {
        method: "GET",
        headers: {
          "X-User-Roles": "Subject",
          "X-User-Id": "sub-001",
        },
      });
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(false);
      expect(result.status).toBe(403);
      expect(result.body.detail).toContain(
        "Access denied: Subject principal is not authorized"
      );
      expect(consoleSpy).toHaveBeenCalledWith(
        expect.stringContaining(
          "403 Forbidden: Subject role attempted to access administrative route"
        )
      );
    });

    it("should block administrative eCRF mutation attempts from Subject principal", async () => {
      const req = new Request(
        "http://localhost:8000/api/v1/execution/subjects",
        {
          method: "POST",
          headers: {
            "X-User-Roles": "subject",
            "X-User-Id": "sub-001",
          },
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(false);
      expect(result.status).toBe(403);
    });
  });

  describe("Dual-Signature Header Validation", () => {
    it("should reject signature-gated mutations missing X-Sig-Token and log console error", async () => {
      const req = new Request(
        "http://localhost:8000/api/v1/execution/queries/sync",
        {
          method: "POST",
          headers: {
            "X-User-Roles": "Data Manager",
            "X-User-Id": "user-001",
          },
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(false);
      expect(result.status).toBe(401);
      expect(result.body.detail).toBe("REAUTHENTICATION_REQUIRED");
      expect(consoleSpy).toHaveBeenCalledWith(
        expect.stringContaining(
          "Missing or invalid e-signature header (X-Sig-Token)"
        )
      );
    });

    it("should accept signature-gated mutations when valid X-Sig-Token is supplied", async () => {
      const req = new Request(
        "http://localhost:8000/api/v1/execution/queries/sync",
        {
          method: "POST",
          headers: {
            "X-User-Roles": "Data Manager",
            "X-User-Id": "user-001",
            "X-Sig-Token": "valid-reauth-sig-token-jwt",
          },
        }
      );
      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(true);
    });

    it("should verify valid X-Gateway-Signature HMAC-SHA256 headers generated by browser Crypto API", async () => {
      const userId = "usr-123";
      const roles = "Sponsor Admin";
      const timestamp = "1700000000";
      const changeReason = "Initial baseline release";

      const validSig = await generateGatewaySignature(
        userId,
        roles,
        timestamp,
        "2",
        changeReason,
        TEST_GATEWAY_SECRET
      );

      const req = new Request("http://localhost:8000/designer/studies", {
        method: "GET",
        headers: {
          "X-User-Id": userId,
          "X-User-Roles": roles,
          "X-Gateway-Timestamp": timestamp,
          "X-Gateway-Signature": validSig,
          "X-Signature-Version": "2",
          "X-Change-Reason": changeReason,
        },
      });

      const result = await validateGatewayRequest(req, {
        secret: TEST_GATEWAY_SECRET,
      });
      expect(result.valid).toBe(true);
    });

    it("rejects a signed request when no secret is configured, even if the signature is genuine", async () => {
      const timestamp = "1700000000";
      const validSig = await generateGatewaySignature(
        "usr-123",
        "Sponsor Admin",
        timestamp,
        "2",
        null,
        TEST_GATEWAY_SECRET
      );

      const req = new Request("http://localhost:8000/designer/studies", {
        method: "GET",
        headers: {
          "X-User-Id": "usr-123",
          "X-User-Roles": "Sponsor Admin",
          "X-Gateway-Timestamp": timestamp,
          "X-Gateway-Signature": validSig,
          "X-Signature-Version": "2",
        },
      });

      const result = await validateGatewayRequest(req);
      expect(result.valid).toBe(false);
      expect(result.status).toBe(401);
      expect(consoleSpy).toHaveBeenCalledWith(
        expect.stringContaining("has no secret to verify it")
      );
    });

    it("keeps the gateway simulator, fetch router, and any gateway secret out of the library's root export", () => {
      expect(uiRoot).not.toHaveProperty("GATEWAY_SECRET");
      expect(uiRoot).not.toHaveProperty("validateGatewayRequest");
      expect(uiRoot).not.toHaveProperty("isGatewayApiCall");
      expect(uiRoot).not.toHaveProperty("http");
      expect(uiRoot).not.toHaveProperty("HttpResponse");
      expect(uiRoot).not.toHaveProperty("passthrough");
      expect(uiRoot).not.toHaveProperty("isPassthroughResponse");
      expect(uiRoot).not.toHaveProperty("getResponse");
      expect(uiRoot).not.toHaveProperty("installMockFetchRouter");
      expect(uiRoot).not.toHaveProperty("setupMockServer");
      expect(mockGatewayModule).toHaveProperty("verifyGatewaySignature");
      expect(mockGatewayModule).not.toHaveProperty("generateGatewaySignature");
      expect(mockGatewayModule).not.toHaveProperty(
        "generateCanonicalSignature"
      );
      expect(mockGatewayModule).not.toHaveProperty("verifyCanonicalSignature");
      expect(mockGatewayModule).not.toHaveProperty("generateJwtHS256");
    });

    it("should reject invalid/tampered X-Gateway-Signature and log console error", async () => {
      const req = new Request("http://localhost:8000/designer/studies", {
        method: "GET",
        headers: {
          "X-User-Id": "usr-123",
          "X-User-Roles": "Sponsor Admin",
          "X-Gateway-Timestamp": "1700000000",
          "X-Gateway-Signature": "deadbeef1234567890badc0de", // pragma: allowlist secret
          "X-Signature-Version": "2",
        },
      });

      const result = await validateGatewayRequest(req, {
        secret: TEST_GATEWAY_SECRET,
      });
      expect(result.valid).toBe(false);
      expect(result.status).toBe(401);
      expect(result.body.detail).toBe("Invalid gateway signature");
      expect(consoleSpy).toHaveBeenCalledWith(
        expect.stringContaining(
          "Invalid or tampered X-Gateway-Signature header"
        )
      );
    });
  });

  describe("Helper Functions", () => {
    it("should identify signature-gated paths correctly", () => {
      expect(isPathSignatureGated("execution/sign")).toBe(true);
      expect(isPathSignatureGated("execution/approve")).toBe(true);
      expect(isPathSignatureGated("execution/unblind")).toBe(true);
      expect(isPathSignatureGated("execution/read")).toBe(false);
      expect(isPathSignatureGated("")).toBe(false);
    });

    it("should check subject route whitelisting correctly", () => {
      expect(isWhitelistedSubjectRoute("health", "GET")).toBe(true);
      expect(isWhitelistedSubjectRoute("me", "GET")).toBe(true);
      expect(isWhitelistedSubjectRoute("designer/studies", "GET")).toBe(false);
      expect(isWhitelistedSubjectRoute("", "GET")).toBe(false);
    });
  });
});

describe("isGatewayApiCall", () => {
  it("intercepts the gateway port and service paths", () => {
    expect(isGatewayApiCall(new URL("http://localhost:8000/anything"))).toBe(
      true
    );
    expect(
      isGatewayApiCall(new URL("http://localhost:5173/api/v1/studies"))
    ).toBe(true);
    expect(
      isGatewayApiCall(new URL("http://localhost:5173/execution/forms"))
    ).toBe(true);
  });

  it("passes through assets and app routes", () => {
    expect(isGatewayApiCall(new URL("http://localhost:5173/src/main.js"))).toBe(
      false
    );
    expect(isGatewayApiCall(new URL("http://localhost:5173/studies/1"))).toBe(
      false
    );
  });
});

describe("In-Process Mock Fetch Router (http, HttpResponse, passthrough, getResponse, installMockFetchRouter, setupMockServer)", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("normalizes base paths with leading and trailing slashes", () => {
    expect(normalizeMswBasePath(undefined)).toBe("/");
    expect(normalizeMockBasePath("demo/web")).toBe("/demo/web/");
    expect(normalizeMockBasePath("/demo/portal/")).toBe("/demo/portal/");
  });

  it("supports HttpResponse.json, text, arrayBuffer, null-body 204, new HttpResponse, and passthrough detection", async () => {
    const jsonRes = HttpResponse.json({ ok: true }, { status: 201 });
    expect(jsonRes.status).toBe(201);
    expect(jsonRes.headers.get("Content-Type")).toBe("application/json");
    expect(await jsonRes.json()).toEqual({ ok: true });

    const problemRes = HttpResponse.json(
      { title: "Forbidden" },
      { status: 403, headers: { "Content-Type": "application/problem+json" } }
    );
    expect(problemRes.headers.get("Content-Type")).toBe(
      "application/problem+json"
    );

    const noContent = HttpResponse.json(null, { status: 204 });
    expect(noContent.status).toBe(204);

    const xmlRes = new HttpResponse("<odm />", {
      status: 200,
      headers: { "Content-Type": "application/xml" },
    });
    expect(await xmlRes.text()).toBe("<odm />");

    const textRes = HttpResponse.text("plain");
    expect(textRes.headers.get("Content-Type")).toContain("text/plain");
    expect(await textRes.text()).toBe("plain");

    const binRes = HttpResponse.arrayBuffer(new Uint8Array([1, 2, 3]));
    expect(binRes.headers.get("Content-Length")).toBe("3");
    expect(new Uint8Array(await binRes.arrayBuffer())).toEqual(
      new Uint8Array([1, 2, 3])
    );

    expect(HttpResponse.error().type).toBe("error");

    const pass = passthrough();
    expect(isPassthroughResponse(pass)).toBe(true);
    expect(pass.headers.get("x-msw-intention")).toBe("passthrough");
    expect(isPassthroughResponse(jsonRes)).toBe(false);
    expect(isPassthroughResponse(null)).toBe(false);
  });

  it("matches HTTP methods, * wildcards, :param segments, encoded NodeRefs, and falls through on undefined", async () => {
    const seenPolicyHeaders = [];
    const handlers = [
      http.get("*/health", () => HttpResponse.json({ root: true })),
      http.get("*/api/v1/kernel/health", () =>
        HttpResponse.json({ kernel: true })
      ),
      http.all("*/api/*", async ({ request }) => {
        seenPolicyHeaders.push(request.headers.get("X-Test-Actor"));
        if (request.headers.get("X-Deny") === "1") {
          return HttpResponse.json({ denied: true }, { status: 403 });
        }
        return undefined;
      }),
      http.post(
        "*/api/v1/kernel/observations/:observationRef/verifications",
        async ({ request, params }) => {
          const payload = await request.json();
          return HttpResponse.json({
            ref: params.observationRef,
            note: payload.note,
          });
        }
      ),
      http.put("/local/:itemId", ({ params }) =>
        HttpResponse.json({ method: "PUT", itemId: params.itemId })
      ),
      http.patch("http://localhost:8000/exact/:code", ({ params }) =>
        HttpResponse.json({ method: "PATCH", code: params.code })
      ),
      http.delete(/\/regex-items\/[0-9]+$/, () =>
        HttpResponse.json({ deleted: true })
      ),
      http.head("*/api/v1/ping", () => new HttpResponse(null, { status: 204 })),
      http.options(
        "*/api/v1/ping",
        () => new HttpResponse(null, { status: 204 })
      ),
    ];

    // */health must not shadow */api/v1/kernel/health
    const rootHealth = await getResponse(
      handlers,
      new Request("http://localhost:8000/health")
    );
    expect(await rootHealth.json()).toEqual({ root: true });

    const kernelHealth = await getResponse(
      handlers,
      new Request("http://localhost:8000/api/v1/kernel/health")
    );
    expect(await kernelHealth.json()).toEqual({ kernel: true });

    // Policy handler falls through without consuming POST JSON body and decodes URL-encoded NodeRef
    const encodedRef = encodeURIComponent(
      "observation:01960000-0000-7000-8000-000000000951@2"
    );
    const verifyRes = await getResponse(
      handlers,
      new Request(
        `https://cadence.example/cadence-clinical/demo/api/v1/kernel/observations/${encodedRef}/verifications`,
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-Test-Actor": "cra-01",
          },
          body: JSON.stringify({ note: "SDV complete" }),
        }
      )
    );
    expect(seenPolicyHeaders).toEqual(["cra-01"]);
    expect(await verifyRes.json()).toEqual({
      ref: "observation:01960000-0000-7000-8000-000000000951@2",
      note: "SDV complete",
    });

    // Policy handler short-circuits with 403 when denied
    const deniedRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/api/v1/kernel/observations/obs-1", {
        headers: { "X-Deny": "1" },
      })
    );
    expect(deniedRes.status).toBe(403);

    // Direct handler.run({ request }) contract
    const putRoute = handlers[4];
    expect(
      await putRoute.run({ request: new Request("http://localhost/local/42") })
    ).toBeNull();
    const putMatched = await putRoute.run({
      request: new Request("http://localhost/local/42", { method: "PUT" }),
    });
    expect(await putMatched.response.json()).toEqual({
      method: "PUT",
      itemId: "42",
    });

    // Exact origin + port, RegExp, HEAD, OPTIONS, and stripped gateway service prefix
    const patchRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/exact/A1", { method: "PATCH" })
    );
    expect(await patchRes.json()).toEqual({ method: "PATCH", code: "A1" });

    const delRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/regex-items/99", { method: "DELETE" })
    );
    expect(await delRes.json()).toEqual({ deleted: true });

    const headRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/execution/api/v1/ping", {
        method: "HEAD",
      })
    );
    expect(headRes.status).toBe(204);

    const optRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/api/v1/ping", { method: "OPTIONS" })
    );
    expect(optRes.status).toBe(204);
  });

  it("installs idempotently, coordinates underneath authorizedFetch, and supports setupMockServer lifecycle", async () => {
    const passthroughCalls = [];
    const baseFetch = vi.fn(async (input) => {
      const url = input instanceof Request ? input.url : String(input);
      passthroughCalls.push(url);
      return HttpResponse.json({ source: "network", url });
    });

    // Simulate installAuthorizedFetch running BEFORE installMockFetchRouter
    let innerTransport = baseFetch;
    const authorizedWrapper = async (input, init = {}) => {
      const headers = new Headers(
        init.headers || (input instanceof Request ? input.headers : undefined)
      );
      headers.set("X-Injected-Auth", "Bearer tok-xyz");
      return innerTransport(input, { ...init, headers });
    };
    authorizedWrapper.__cadenceAuthorized = true;
    authorizedWrapper.__cadenceGetTransport = () => innerTransport;
    authorizedWrapper.__cadenceSetTransport = (next) => {
      innerTransport = next;
    };

    const fakeTarget = {
      location: new URL("https://demo.cadence.clinical/cadence-clinical/demo/"),
      fetch: authorizedWrapper,
    };

    const router = installMockFetchRouter({
      target: fakeTarget,
      handlers: [
        http.get("*/api/v1/echo-auth", ({ request }) =>
          HttpResponse.json({ auth: request.headers.get("X-Injected-Auth") })
        ),
        http.get("*/assets/*", () => passthrough()),
      ],
      onUnhandledRequest: "error",
    });

    // Idempotent second install returns same controller
    expect(installMockFetchRouter({ target: fakeTarget })).toBe(router);

    const authEcho = await fakeTarget.fetch("/api/v1/echo-auth");
    expect(await authEcho.json()).toEqual({ auth: "Bearer tok-xyz" });

    const assetPass = await fakeTarget.fetch("/assets/chunk.js");
    expect(await assetPass.json()).toMatchObject({ source: "network" });
    expect(passthroughCalls).toEqual(["/assets/chunk.js"]);

    await expect(fakeTarget.fetch("/unhandled")).rejects.toThrow(
      /Unhandled GET/
    );

    router.uninstall();
    expect(innerTransport).toBe(baseFetch);

    // setupMockServer lifecycle (listen, use override, resetHandlers, close)
    vi.stubGlobal("fetch", baseFetch);
    const server = setupMockServer(
      http.get("*/api/v1/items", () => HttpResponse.json({ items: ["seed"] })),
      http.all("*", () =>
        HttpResponse.json({ error: "DEMO_UNMOCKED_ENDPOINT" }, { status: 501 })
      )
    );
    server.listen({ onUnhandledFrame: "error" });

    expect(
      await (await fetch("http://localhost:8000/api/v1/items")).json()
    ).toEqual({ items: ["seed"] });

    // server.use prepends override ahead of base handlers and catch-all
    server.use(
      http.get("*/api/v1/items", () =>
        HttpResponse.json({ items: ["override"] })
      )
    );
    expect(
      await (await fetch("http://localhost:8000/api/v1/items")).json()
    ).toEqual({ items: ["override"] });

    server.resetHandlers();
    expect(
      await (await fetch("http://localhost:8000/api/v1/items")).json()
    ).toEqual({ items: ["seed"] });

    server.close();
    expect(globalThis.fetch).toBe(baseFetch);
  });

  it("evaluates demo boundary requests for off-origin, invalid gateway, unmocked demo, and live passthrough", async () => {
    const consoleSpy = vi.spyOn(console, "error").mockImplementation(() => {});
    vi.stubGlobal("location", new URL("http://localhost:5173"));
    try {
      const offOriginDemo = await evaluateDemoBoundaryRequest(
        new Request("https://external.example.org/telemetry"),
        { demoActive: true, appLabel: "demo" }
      );
      expect(offOriginDemo.passthrough).toBe(false);
      expect(offOriginDemo.status).toBe(503);
      expect(offOriginDemo.body.error).toBe("DEMO_OFF_ORIGIN_BLOCKED");

      const offOriginLive = await evaluateDemoBoundaryRequest(
        new Request("https://external.example.org/telemetry"),
        { demoActive: false }
      );
      expect(offOriginLive).toEqual({ passthrough: true });

      const invalidPrefix = await evaluateDemoBoundaryRequest(
        new Request("http://localhost:8000/invalid-prefix/test"),
        { demoActive: true }
      );
      expect(invalidPrefix.passthrough).toBe(false);
      expect(invalidPrefix.status).toBe(400);

      const unmockedDemo = await evaluateDemoBoundaryRequest(
        new Request("http://localhost:8000/api/v1/unmocked"),
        { demoActive: true, appLabel: "Subject Portal demo" }
      );
      expect(unmockedDemo.passthrough).toBe(false);
      expect(unmockedDemo.status).toBe(501);
      expect(unmockedDemo.body.error).toBe("DEMO_UNMOCKED_ENDPOINT");

      const unmockedLive = await evaluateDemoBoundaryRequest(
        new Request("http://localhost:8000/api/v1/unmocked"),
        { demoActive: false }
      );
      expect(unmockedLive).toEqual({ passthrough: true });
    } finally {
      consoleSpy.mockRestore();
    }
  });

  it("createMockGatewayStarter activates only in demo or opt-in mode, memoizes singleton controller, and resets cleanly", async () => {
    const baseFetch = vi.fn(async () => new Response("live", { status: 200 }));
    const fakeTarget = {
      fetch: baseFetch,
      location: new URL("http://localhost:3000/cadence-clinical/demo/"),
    };
    const infoSpy = vi.spyOn(console, "info").mockImplementation(() => {});
    const startGateway = createMockGatewayStarter({
      getHandlers: () => [
        http.get("*/api/v1/ping", () => HttpResponse.json({ mocked: true })),
      ],
      isDemoBuild: (env) =>
        env?.MODE === "demo" || env?.VITE_DEMO_MODE === "true",
      startedLogMessage: "[Mock Gateway] Started",
    });

    try {
      const skipped = await startGateway({
        env: { MODE: "production" },
        target: /** @type {any} */ (fakeTarget),
      });
      expect(skipped).toBeNull();
      expect(fakeTarget.fetch).toBe(baseFetch);

      const started = await startGateway({
        env: { MODE: "demo" },
        target: /** @type {any} */ (fakeTarget),
      });
      expect(started).not.toBeNull();
      expect(infoSpy).toHaveBeenCalledWith("[Mock Gateway] Started");

      const res = await fakeTarget.fetch("/api/v1/ping");
      expect(await res.json()).toEqual({ mocked: true });

      started.uninstall();
      expect(fakeTarget.fetch).toBe(baseFetch);
    } finally {
      startGateway.reset();
      infoSpy.mockRestore();
    }
  });
});
