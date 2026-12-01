import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import * as mockGatewayModule from "../mockGateway.js";
import {
  isGatewayApiCall,
  validateGatewayRequest,
  isWhitelistedSubjectRoute,
  isPathSignatureGated,
  normalizeMockBasePath,
  normalizeMswBasePath,
  matchMockRoutePattern,
  HttpResponse,
  passthrough,
  isPassthroughResponse,
  http,
  getResponse,
  installMockFetchRouter,
  setupMockServer,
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

    it("keeps the gateway simulator and any gateway secret out of the library's root export", () => {
      expect(uiRoot).not.toHaveProperty("GATEWAY_SECRET");
      expect(uiRoot).not.toHaveProperty("validateGatewayRequest");
      expect(uiRoot).not.toHaveProperty("isGatewayApiCall");
      expect(uiRoot).not.toHaveProperty("http");
      expect(uiRoot).not.toHaveProperty("HttpResponse");
      expect(uiRoot).not.toHaveProperty("installMockFetchRouter");
      expect(uiRoot).not.toHaveProperty("setupMockServer");
      expect(mockGatewayModule).toHaveProperty("verifyGatewaySignature");
      expect(mockGatewayModule).toHaveProperty("http");
      expect(mockGatewayModule).toHaveProperty("HttpResponse");
      expect(mockGatewayModule).toHaveProperty("installMockFetchRouter");
      expect(mockGatewayModule).toHaveProperty("setupMockServer");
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

describe("In-Process Fetch Router, Route Matching & Mock Server", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("normalizes base paths and matches wildcard, subpath, and URL-encoded :param patterns", () => {
    expect(normalizeMockBasePath(undefined)).toBe("/");
    expect(normalizeMockBasePath("demo/web")).toBe("/demo/web/");
    expect(normalizeMswBasePath("/demo/portal/")).toBe("/demo/portal/");

    expect(
      matchMockRoutePattern("*", "https://example.org/any/path?a=1")
    ).toEqual({});
    expect(
      matchMockRoutePattern(
        "*/health",
        "http://127.0.0.1:3002/cadence-clinical/demo/health"
      )
    ).toEqual({});
    expect(
      matchMockRoutePattern("*/health", "http://127.0.0.1:3002/healthcheck")
    ).toBeNull();
    expect(
      matchMockRoutePattern(
        "*/api/v1/kernel/observations/:observationRef/corrections",
        "http://localhost:8000/api/v1/kernel/observations/observation%3A0001%401/corrections?studyId=CAD-101"
      )
    ).toEqual({
      observationRef: "observation:0001@1",
    });
    expect(
      matchMockRoutePattern(
        "/api/v1/studies/:studyId/sites/:siteId",
        "http://localhost:3000/api/v1/studies/CAD-101/sites/SITE%2F101"
      )
    ).toEqual({
      studyId: "CAD-101",
      siteId: "SITE/101",
    });
    // Malformed percent encoding falls back to raw segment without throwing
    expect(
      matchMockRoutePattern(
        "/api/v1/items/:itemId",
        "http://localhost:3000/api/v1/items/%E0%A4%A"
      )
    ).toEqual({
      itemId: "%E0%A4%A",
    });
  });

  it("supports HttpResponse serializers, binary bodies, passthrough detection, and undefined fallthrough", async () => {
    const jsonRes = HttpResponse.json(
      { ok: true },
      { status: 201, headers: { "X-Custom": "1" } }
    );
    expect(jsonRes.status).toBe(201);
    expect(jsonRes.headers.get("Content-Type")).toBe("application/json");
    expect(jsonRes.headers.get("X-Custom")).toBe("1");
    expect(await jsonRes.json()).toEqual({ ok: true });

    const textRes = HttpResponse.text("plain");
    expect(textRes.headers.get("Content-Type")).toContain("text/plain");
    expect(await textRes.text()).toBe("plain");

    const htmlRes = HttpResponse.html("<p>ok</p>");
    expect(htmlRes.headers.get("Content-Type")).toContain("text/html");
    expect(await htmlRes.text()).toBe("<p>ok</p>");

    const bytes = new Uint8Array([1, 2, 3, 4]);
    const binRes = new HttpResponse(bytes, {
      status: 200,
      headers: { "Content-Type": "application/octet-stream" },
    });
    expect(new Uint8Array(await binRes.arrayBuffer())).toEqual(bytes);
    expect(HttpResponse.arrayBuffer(bytes.buffer).status).toBe(200);
    expect(HttpResponse.error().type).toBe("error");

    const passRes = passthrough();
    expect(isPassthroughResponse(passRes)).toBe(true);
    expect(passRes.headers.get("x-msw-intention")).toBe("passthrough");
    expect(isPassthroughResponse(jsonRes)).toBe(false);

    const handlers = [
      http.get("*/api/v1/econsent/*", ({ request }) => {
        if (new URL(request.url).pathname.endsWith("/special")) {
          return undefined;
        }
        return HttpResponse.json({ source: "generic" });
      }),
      http.get("*/api/v1/econsent/special", () =>
        HttpResponse.json({ source: "specialized" })
      ),
    ];

    const fallthroughRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/api/v1/econsent/special")
    );
    expect(await fallthroughRes.json()).toEqual({ source: "specialized" });

    const unmatchedRes = await getResponse(
      handlers,
      new Request("http://localhost:8000/api/v1/other", { method: "POST" })
    );
    expect(unmatchedRes).toBeUndefined();
  });

  it("installs an idempotent fetch router with prepareRequest, passthrough delegation, and stop teardown", async () => {
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    const underlyingFetch = vi.fn(async (input) =>
      HttpResponse.json({ upstream: String(input) })
    );
    const fakeTarget = {
      location: { href: "http://127.0.0.1:3002/cadence-clinical/demo/" },
      fetch: underlyingFetch,
    };

    try {
      const controller = await installMockFetchRouter({
        target: fakeTarget,
        startedLogMessage: "[MockRouter] Ready",
        prepareRequest: ({ headers }) => {
          headers.set("X-Prepared-Auth", "demo-token");
        },
        handlers: [
          http.get("*/api/v1/studies/:studyId", ({ params, request }) =>
            HttpResponse.json({
              studyId: params.studyId,
              auth: request.headers.get("X-Prepared-Auth"),
            })
          ),
          http.get("*/assets/*", () => passthrough()),
        ],
      });

      const duplicate = await installMockFetchRouter({ target: fakeTarget });
      expect(duplicate).toBe(controller);
      expect(logSpy).toHaveBeenCalledTimes(1);

      const apiRes = await fakeTarget.fetch("/api/v1/studies/CADENCE-101");
      expect(apiRes.url).toBe(
        "http://127.0.0.1:3002/api/v1/studies/CADENCE-101"
      );
      expect(await apiRes.json()).toEqual({
        studyId: "CADENCE-101",
        auth: "demo-token",
      });
      expect(underlyingFetch).not.toHaveBeenCalled();

      const assetRes = await fakeTarget.fetch("./assets/chunk.js");
      expect(await assetRes.json()).toEqual({
        upstream: "./assets/chunk.js",
      });
      expect(underlyingFetch).toHaveBeenCalledTimes(1);

      controller.stop();
      expect(fakeTarget.fetch).toBe(underlyingFetch);
    } finally {
      logSpy.mockRestore();
    }
  });

  it("supports setupMockServer listen, runtime use overrides, resetHandlers, unhandled error mode, and close", async () => {
    const originalFetch = globalThis.fetch;
    const server = setupMockServer(
      http.get("*/api/v1/ping", () => HttpResponse.json({ version: 1 })),
      http.post("*/api/v1/items", () =>
        HttpResponse.json({ created: true }, { status: 201 })
      ),
      http.put("*/api/v1/items/:id", ({ params }) =>
        HttpResponse.json({ updated: params.id })
      ),
      http.patch("*/api/v1/items/:id", ({ params }) =>
        HttpResponse.json({ patched: params.id })
      ),
      http.delete(
        "*/api/v1/items/:id",
        () => new HttpResponse(null, { status: 204 })
      ),
      http.head("*/api/v1/ping", () => new HttpResponse(null, { status: 200 })),
      http.options(
        "*/api/v1/ping",
        () => new HttpResponse(null, { status: 204 })
      )
    );

    server.listen({ onUnhandledRequest: "error" });
    try {
      const initial = await fetch("http://localhost:8000/api/v1/ping");
      expect(await initial.json()).toEqual({ version: 1 });

      server.use(
        http.get("*/api/v1/ping", () => HttpResponse.json({ version: 2 }))
      );
      const overridden = await fetch("http://localhost:8000/api/v1/ping");
      expect(await overridden.json()).toEqual({ version: 2 });

      server.resetHandlers();
      const restored = await fetch("http://localhost:8000/api/v1/ping");
      expect(await restored.json()).toEqual({ version: 1 });

      expect(
        (await fetch("http://localhost:8000/api/v1/items", { method: "POST" }))
          .status
      ).toBe(201);
      expect(
        (await fetch("http://localhost:8000/api/v1/items/9", { method: "PUT" }))
          .status
      ).toBe(200);
      expect(
        (
          await fetch("http://localhost:8000/api/v1/items/9", {
            method: "PATCH",
          })
        ).status
      ).toBe(200);
      expect(
        (
          await fetch("http://localhost:8000/api/v1/items/9", {
            method: "DELETE",
          })
        ).status
      ).toBe(204);
      expect(
        (await fetch("http://localhost:8000/api/v1/ping", { method: "HEAD" }))
          .status
      ).toBe(200);
      expect(
        (
          await fetch("http://localhost:8000/api/v1/ping", {
            method: "OPTIONS",
          })
        ).status
      ).toBe(204);

      await expect(
        fetch("http://localhost:8000/api/v1/unknown")
      ).rejects.toThrow(/Unhandled GET/);
    } finally {
      server.close();
    }

    expect(globalThis.fetch).toBe(originalFetch);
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
});
