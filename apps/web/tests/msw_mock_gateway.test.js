import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import {
  buildWebGatewayHandlers,
  gatewayHandlers,
} from "../src/mocks/handlers.js";
import { generateGatewaySignature } from "ui/signing";
import { SIGNED_ENDPOINT_CONTRACTS } from "ui/testing";

// The browser never holds the gateway secret; this one exists only to mint a well-formed signature.
const TEST_GATEWAY_SECRET = "web-mock-gateway-test-secret"; // pragma: allowlist secret

describe("Web App MSW Mock Gateway Interceptor Integration Tests", () => {
  let consoleSpy;

  beforeEach(() => {
    consoleSpy = vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    consoleSpy.mockRestore();
  });

  const runHandler = async (url, method = "GET", headers = {}, body = null) => {
    const req = new Request(url, {
      method,
      headers,
      body: body ? JSON.stringify(body) : null,
    });
    // Call MSW handler directly with request
    for (const handler of gatewayHandlers) {
      const result = await handler.run({ request: req });
      if (result && result.response) {
        return result.response;
      }
    }
    return null;
  };

  it("intercepts requests with invalid path prefixes, logs warning/error, and returns 400", async () => {
    const response = await runHandler(
      "http://localhost:8000/unregistered/service"
    );
    expect(response).not.toBeNull();
    expect(response.status).toBe(400);
    const data = await response.json();
    expect(data.error).toBe("INVALID_PATH_PREFIX");
    expect(consoleSpy).toHaveBeenCalledWith(
      expect.stringContaining("Invalid path prefix intercepted")
    );
  });

  it("intercepts signature-gated mutations missing X-Sig-Token and returns 401 REAUTHENTICATION_REQUIRED", async () => {
    const response = await runHandler(
      "http://localhost:8000/api/v1/execution/forms/form-a/queries/query-a/close",
      "POST",
      {
        "X-User-Roles": "Data Manager",
        "X-User-Id": "usr-dm",
      },
      { blocks: [] }
    );

    expect(response).not.toBeNull();
    expect(response.status).toBe(401);
    const data = await response.json();
    expect(data.detail).toBe("REAUTHENTICATION_REQUIRED");
    expect(consoleSpy).toHaveBeenCalledWith(
      expect.stringContaining(
        "Missing or invalid e-signature header (X-Sig-Token)"
      )
    );
  });

  it("returns 403 Forbidden for unwhitelisted administrative requests from Subject role", async () => {
    const response = await runHandler(
      "http://localhost:8000/api/v1/studies",
      "GET",
      {
        "X-User-Roles": "Subject",
        "X-User-Id": "sub-101",
      }
    );

    expect(response).not.toBeNull();
    expect(response.status).toBe(403);
    const data = await response.json();
    expect(data.detail).toContain(
      "Access denied: Subject principal is not authorized"
    );
    expect(consoleSpy).toHaveBeenCalledWith(
      expect.stringContaining(
        "403 Forbidden: Subject role attempted to access administrative route"
      )
    );
  });

  it("rejects an X-Gateway-Signature it has no secret to verify instead of trusting it", async () => {
    const timestamp = "1700000000";
    const sig = await generateGatewaySignature(
      "user-001",
      "Sponsor Admin",
      timestamp,
      "2",
      null,
      TEST_GATEWAY_SECRET
    );

    const response = await runHandler(
      "http://localhost:8000/designer/studies",
      "GET",
      {
        "X-User-Id": "user-001",
        "X-User-Roles": "Sponsor Admin",
        "X-Gateway-Timestamp": timestamp,
        "X-Gateway-Signature": sig,
        "X-Signature-Version": "2",
      }
    );

    // The dev mock gateway ships no secret, so it fails closed on a signature it cannot check.
    expect(response).not.toBeNull();
    expect(response.status).toBe(401);
    const data = await response.json();
    expect(data.detail).toBe("Invalid gateway signature");
  });

  describe("Strict Fail-Closed Demo Gateway Boundary (Pre-Handler)", () => {
    const demoHandlers = buildWebGatewayHandlers({ forceDemo: true });

    const runDemoHandler = async (
      url,
      method = "GET",
      headers = {},
      body = null
    ) => {
      const req = new Request(url, {
        method,
        headers: {
          ...(body ? { "Content-Type": "application/json" } : {}),
          ...headers,
        },
        body: body ? JSON.stringify(body) : null,
      });
      for (const handler of demoHandlers) {
        const result = await handler.run({ request: req });
        if (result && result.response) {
          return result.response;
        }
      }
      return null;
    };

    it("enforces HTTP 401 REAUTHENTICATION_REQUIRED across every signed endpoint in the cryptographic contract even when demo handlers are mounted", async () => {
      expect(SIGNED_ENDPOINT_CONTRACTS.length).toBeGreaterThanOrEqual(32);

      for (const contract of SIGNED_ENDPOINT_CONTRACTS) {
        const concretePath = contract.path.replace(/\{[^}]+\}/g, "sample-id");
        const response = await runDemoHandler(
          `http://localhost:8000${concretePath}`,
          contract.method,
          {
            "X-User-Roles": "Sponsor Admin",
            "X-User-Id": "usr-admin",
          },
          contract.method === "GET" ? null : {}
        );
        expect(
          response,
          `Expected 401 response for ${contract.method} ${contract.path}`
        ).not.toBeNull();
        expect(
          response.status,
          `Expected 401 for ${contract.method} ${contract.path}`
        ).toBe(401);
        const data = await response.json();
        expect(data.detail).toBe("REAUTHENTICATION_REQUIRED");
      }
    });

    it("rejects missing or <10 character X-Change-Reason on reason-gated mutations instead of injecting a demo default", async () => {
      const gatedMutations = [
        {
          method: "POST",
          path: "/api/v1/execution/forms/queries/escalate?study_id=DEMO-01",
          body: {},
        },
        {
          method: "POST",
          path: "/api/v1/execution/forms/form-1/queries",
          body: { field_key: "pulse", message: "Verify reading" },
        },
        {
          method: "PUT",
          path: "/api/v1/execution/forms/form-1/values",
          body: { values: { pulse: 72 } },
        },
        {
          method: "POST",
          path: "/api/v1/kernel/observations/observation:00000000-0000-0000-0000-000000000001/corrections",
          body: { value: { type: "quantity", amount: 120, unit: "mm[Hg]" } },
        },
        {
          method: "POST",
          path: "/api/v1/kernel/observations/observation:00000000-0000-0000-0000-000000000001/verifications",
          body: { outcome: "verified" },
        },
        {
          method: "POST",
          path: "/api/v1/kernel/observations/observation:00000000-0000-0000-0000-000000000001/reviews",
          body: { outcome: "reviewed" },
        },
        {
          method: "POST",
          path: "/api/v1/kernel/locks",
          headers: { "X-Sig-Token": "demo_sig_tok_valid" },
          body: { scope: "study" },
        },
      ];

      for (const mutation of gatedMutations) {
        const missingResp = await runDemoHandler(
          `http://localhost:8000${mutation.path}`,
          mutation.method,
          {
            "X-User-Roles": "Sponsor Admin,Data Manager,CRC",
            "X-User-Id": "usr-dm",
            ...(mutation.headers || {}),
          },
          mutation.body
        );
        expect(
          missingResp?.status,
          `Missing X-Change-Reason should be rejected on ${mutation.method} ${mutation.path}`
        ).toBe(422);

        const shortResp = await runDemoHandler(
          `http://localhost:8000${mutation.path}`,
          mutation.method,
          {
            "X-User-Roles": "Sponsor Admin,Data Manager,CRC",
            "X-User-Id": "usr-dm",
            "X-Change-Reason": "too short",
            ...(mutation.headers || {}),
          },
          mutation.body
        );
        expect(
          shortResp?.status,
          `Short X-Change-Reason should be rejected on ${mutation.method} ${mutation.path}`
        ).toBe(422);
      }
    });

    it("enforces X-Sig-Token on newly merged Allocate, Atlas, and Beacon signed product endpoints", async () => {
      const productSignedEndpoints = [
        "/api/v1/allocate/rtsm/kits/seed-inventory",
        "/api/v1/allocate/unblinding/emergency",
        "/api/v1/atlas/startup/greenlight/certify",
        "/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/consent",
        "/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/consent/withdraw",
      ];

      for (const path of productSignedEndpoints) {
        const res = await runDemoHandler(
          `http://localhost:8000${path}`,
          "POST",
          {
            "X-User-Roles": "PI,Sponsor Admin,Data Manager",
            "X-User-Id": "usr-pi",
            "X-Change-Reason": "Valid reason exceeding ten characters",
          },
          {}
        );
        expect(
          res?.status,
          `Missing X-Sig-Token should fail closed with 401 on POST ${path}`
        ).toBe(401);
        const body = await res.json();
        expect(body.error).toBe("REAUTHENTICATION_REQUIRED");
      }
    });
  });
});
