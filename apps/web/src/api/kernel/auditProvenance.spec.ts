import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  createLegalHoldIdempotencyKey,
  formatKernelProvenanceError,
  kernelAuditProvenanceApi,
  MAX_CHECKPOINT_VERIFY_ENTRIES,
  validateCheckpointVerifyPayload,
  type KernelAuditCheckpoint,
  type KernelAuditEvidenceEntry,
} from "./auditProvenance";

const { mockGet, mockPost } = vi.hoisted(() => ({
  mockGet: vi.fn(),
  mockPost: vi.fn(),
}));

vi.mock("./shared", async (importOriginal) => {
  const actual = await importOriginal<typeof import("./shared")>();
  return {
    ...actual,
    kernelClient: {
      GET: mockGet,
      POST: mockPost,
    },
  };
});

const SAMPLE_CHECKPOINT: KernelAuditCheckpoint = {
  checkpoint_id: "0195a8f0-7c21-7d3a-9e14-2b8c4d1f0a11",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  chain_id: "kernel.audit.primary",
  entry_count: 14820, // deid-ignore
  final_digest: "a9f3c2d81e4b6079c3f14a5b2e8d9c0f", // pragma: allowlist secret
  cutoff_at_utc: "2026-12-14T04:45:00Z",
  sealed_at_utc: "2026-12-14T04:45:12Z",
  sealed_by: "cadence-kernel-sealer@cadence.clinical",
  key_id: "kid-cadence-demo-2026-q4",
  algorithm: "ECDSA-P256-SHA256",
  envelope_version: "v1",
  signature_base64: "MEUCIQDN3y7P8r2xQ4kL9mN5vW1cX6zB8hJ0fG3tR5uY2iO9wA==", // pragma: allowlist secret
};

const SAMPLE_ENTRY: KernelAuditEvidenceEntry = {
  id: "0195a8f0-0001-7000-8000-000000000001",
  sequence: 1,
  recorded_at: "2026-12-14T04:40:00Z",
  occurred_valid: "2026-12-14T04:40:00Z",
  actor_id: "qa-custodian",
  delegated_client_id: null,
  action: "governance.legal_hold.place",
  outcome: "Succeeded",
  aggregate_type: "LegalHold",
  aggregate_id: "hold-1",
  aggregate_version: 1,
  reason_for_change: "FDA BIMO hold",
  activity_id: "0195a8f0-0001-7000-8000-000000000099",
  changes: "{}",
  predecessor_hash: "0000",
  hash: "abcd1234",
  hash_version: "v1",
};

describe("kernelAuditProvenanceApi", () => {
  beforeEach(() => {
    mockGet.mockReset();
    mockPost.mockReset();
  });

  it("fetches latest signed audit checkpoint", async () => {
    mockGet.mockResolvedValue({
      data: SAMPLE_CHECKPOINT,
      response: new Response(JSON.stringify(SAMPLE_CHECKPOINT), {
        status: 200,
      }),
    });

    const result = await kernelAuditProvenanceApi.getLatestAuditCheckpoint();

    expect(mockGet).toHaveBeenCalledWith(
      "/api/v1/kernel/evidence/audit/checkpoints/latest"
    );
    expect(result.key_id).toBe("kid-cadence-demo-2026-q4");
  });

  it("blocks checkpoint verification client-side when entry count exceeds 10,000", async () => {
    const tooManyEntries = Array.from(
      { length: MAX_CHECKPOINT_VERIFY_ENTRIES + 1 },
      (_, idx) => ({ ...SAMPLE_ENTRY, sequence: idx + 1 })
    );

    await expect(
      kernelAuditProvenanceApi.verifyAuditCheckpoint({
        checkpoint: SAMPLE_CHECKPOINT,
        entries: tooManyEntries,
      })
    ).rejects.toThrow(/10,000-entry synchronous limit/);

    expect(mockPost).not.toHaveBeenCalled();
  });

  it("blocks checkpoint verification client-side when payload exceeds 10 MiB", () => {
    const oversizedEntry: KernelAuditEvidenceEntry = {
      ...SAMPLE_ENTRY,
      changes: "x".repeat(10 * 1024 * 1024 + 256),
    };

    const result = validateCheckpointVerifyPayload({
      checkpoint: SAMPLE_CHECKPOINT,
      entries: [oversizedEntry],
      public_key_pem: null,
      expected_cutoff_at_utc: null,
    });

    expect(result.ok).toBe(false);
    expect(result.error).toMatch(/10 MiB request size limit/);
  });

  it("sends X-Change-Reason, Idempotency-Key, and X-Sig-Token on placeLegalHold", async () => {
    const mockHold = {
      hold_id: "0195a8f1-1001-7a10-8001-000000000001",
      tenant_id: SAMPLE_CHECKPOINT.tenant_id,
      scope: "Study",
      scope_key: "ONC-2026-041",
      status: "Active",
      reason: "FDA BIMO inspection hold",
      placed_by: "qa-custodian",
      placed_at_utc: "2026-12-14T05:00:00Z",
      released_by: null,
      released_at_utc: null,
      release_reason: null,
    };
    mockPost.mockResolvedValue({
      data: mockHold,
      response: new Response(JSON.stringify(mockHold), { status: 200 }),
    });

    const key = createLegalHoldIdempotencyKey("place");
    const secondKey = createLegalHoldIdempotencyKey("place");
    expect(key).not.toBe(secondKey);
    const result = await kernelAuditProvenanceApi.placeLegalHold({
      scope: "Study",
      scopeKey: "ONC-2026-041",
      reason: "FDA BIMO inspection hold",
      idempotencyKey: key,
      sigToken: "sig-tok-123",
    });

    expect(result.hold_id).toBe(mockHold.hold_id);
    expect(mockPost).toHaveBeenCalledWith(
      "/api/v1/kernel/governance/legal-holds",
      expect.objectContaining({
        body: {
          scope: "Study",
          scope_key: "ONC-2026-041",
          reason: "FDA BIMO inspection hold",
        },
        headers: expect.objectContaining({
          "Idempotency-Key": key,
          "X-Sig-Token": "sig-tok-123",
        }),
      })
    );
    const firstCallInit = mockPost.mock.calls[0]?.[1] as
      { headers?: Record<string, string> } | undefined;
    const sentHeaders = firstCallInit?.headers ?? {};
    expect(decodeURIComponent(sentHeaders["X-Change-Reason"])).toBe(
      "FDA BIMO inspection hold"
    );
  });

  it("sends signed headers on releaseLegalHold", async () => {
    const mockReleased = {
      hold_id: "0195a8f1-1001-7a10-8001-000000000001",
      tenant_id: SAMPLE_CHECKPOINT.tenant_id,
      scope: "Study",
      scope_key: "ONC-2026-041",
      status: "Released",
      reason: "FDA BIMO inspection hold",
      placed_by: "qa-custodian",
      placed_at_utc: "2026-12-14T05:00:00Z",
      released_by: "qa-custodian",
      released_at_utc: "2026-12-15T05:00:00Z",
      release_reason: "Inspection closed",
    };
    mockPost.mockResolvedValue({
      data: mockReleased,
      response: new Response(JSON.stringify(mockReleased), { status: 200 }),
    });

    await kernelAuditProvenanceApi.releaseLegalHold({
      holdId: mockReleased.hold_id,
      reason: "Inspection closed",
      idempotencyKey: "lh-release-1",
      sigToken: "sig-tok-456",
    });

    expect(mockPost).toHaveBeenCalledWith(
      "/api/v1/kernel/governance/legal-holds/{holdId}/release",
      expect.objectContaining({
        params: { path: { holdId: mockReleased.hold_id } },
        body: { reason: "Inspection closed" },
        headers: expect.objectContaining({
          "Idempotency-Key": "lh-release-1",
          "X-Sig-Token": "sig-tok-456",
        }),
      })
    );
  });

  it("lists legal holds with include_released query parameter and lists disposition decisions", async () => {
    mockGet.mockResolvedValue({
      data: [],
      response: new Response("[]", { status: 200 }),
    });

    await kernelAuditProvenanceApi.listLegalHolds(true);
    expect(mockGet).toHaveBeenCalledWith(
      "/api/v1/kernel/governance/legal-holds",
      { params: { query: { include_released: true } } }
    );

    await kernelAuditProvenanceApi.listDispositionDecisions();
    expect(mockGet).toHaveBeenCalledWith(
      "/api/v1/kernel/governance/disposition-decisions"
    );
  });

  it("maps RFC 9457 ProblemDetails codes to actionable clinical messages", () => {
    expect(
      formatKernelProvenanceError({
        status: 409,
        data: { code: "K.LegalHold.AlreadyReleased" },
      })
    ).toMatch(/already been released/i);

    expect(
      formatKernelProvenanceError({
        status: 404,
        data: { code: "K.LegalHold.StudyNotFound" },
      })
    ).toMatch(/study was not found/i);

    expect(
      formatKernelProvenanceError({
        status: 422,
        data: { code: "K.LegalHold.ScopeKeyRequired" },
      })
    ).toMatch(/scope key is required/i);

    expect(
      formatKernelProvenanceError({
        status: 403,
        data: { code: "K.Authorization.Denied" },
      })
    ).toMatch(/do not have authority/i);
  });
});
