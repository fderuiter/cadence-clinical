import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { ref } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { clearAuditorQueryCache } from "../../composables/useAuditorQueries";
import { kernelAuditProvenanceApi } from "../../composables/useKernelProvenanceQueries";
import InspectionBinderPortalSection from "./InspectionBinderPortalSection.vue";
import SignedAuditCheckpointPanel from "./SignedAuditCheckpointPanel.vue";

vi.mock("../../composables/useAuditorQueries", async (importOriginal) => {
  const actual =
    await importOriginal<
      typeof import("../../composables/useAuditorQueries")
    >();
  return {
    ...actual,
    useExecutionIntegrityQuery: () => ({
      data: ref({
        verified: true,
        verified_count: 14820, // deid-ignore
        latest_seal_sequence: 418,
        merkle_root_sha256: "a9f3c2d81e4b6079c3f14a5b2e8d9c0f81d4", // pragma: allowlist secret
        verified_at_utc: "2026-12-14T04:45:00Z",
        schema_results: [],
      }),
      isLoading: ref(false),
      isError: ref(false),
      error: ref(null),
      refetch: vi.fn(),
    }),
    useInspectionBindersQuery: () => ({
      data: ref({ items: [], total_count: 0, page: 1, page_size: 20 }),
      isLoading: ref(false),
      isError: ref(false),
      error: ref(null),
      refetch: vi.fn(),
    }),
  };
});

const SAMPLE_CHECKPOINT = {
  checkpoint_id: "0195a8f0-7c21-7d3a-9e14-2b8c4d1f0a11",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  chain_id: "kernel.audit.primary",
  entry_count: 14820, // deid-ignore
  final_digest:
    "a9f3c2d81e4b6079c3f14a5b2e8d9c0f7a1b3c5d7e9f1a2b3c4d5e6f7a8b81d4", // pragma: allowlist secret
  cutoff_at_utc: "2026-12-14T04:45:00Z",
  sealed_at_utc: "2026-12-14T04:45:12Z",
  sealed_by: "cadence-kernel-sealer@cadence.clinical",
  key_id: "kid-cadence-demo-2026-q4",
  algorithm: "ECDSA-P256-SHA256",
  envelope_version: "v1",
  signature_base64: "MEUCIQDN3y7P8r2xQ4kL9mN5vW1cX6zB8hJ0fG3tR5uY2iO9wA==", // pragma: allowlist secret
};

describe("SignedAuditCheckpointPanel & Auditor Portal Tabs", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    clearAuditorQueryCache();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    clearAuditorQueryCache();
    vi.restoreAllMocks();
  });

  it("renders three ClinicalTabs beneath AuditChainVerificationBanner and switches views", async () => {
    vi.spyOn(
      kernelAuditProvenanceApi,
      "getLatestAuditCheckpoint"
    ).mockResolvedValue(SAMPLE_CHECKPOINT);
    vi.spyOn(kernelAuditProvenanceApi, "listLegalHolds").mockResolvedValue([]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "listDispositionDecisions"
    ).mockResolvedValue([]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "checkLegalHoldCapabilities"
    ).mockResolvedValue({
      canPlace: false,
      canRelease: false,
      placeReason: "Read-only auditor",
      releaseReason: "Read-only auditor",
    });

    const wrapper = mount(InspectionBinderPortalSection, {
      global: {
        provide: {
          signatureService: {
            verifySignature: vi.fn(),
            signDocument: vi.fn(),
          },
        },
      },
    });
    await flushPromises();

    const tabs = wrapper.findAll('[role="tab"]');
    expect(tabs.map((t) => t.text())).toEqual([
      "Inspection Binders",
      "Signed Checkpoints",
      "Legal Holds & Dispositions",
    ]);

    await wrapper
      .get('[data-testid="tab-signed-checkpoints"]')
      .trigger("click");
    await vi.waitFor(() => {
      expect(
        wrapper.find('[data-testid="latest-checkpoint-card"]').exists()
      ).toBe(true);
    });

    await wrapper.get('[data-testid="tab-legal-holds"]').trigger("click");
    await vi.waitFor(() => {
      expect(
        wrapper.find('[data-testid="legal-holds-governance-panel"]').exists()
      ).toBe(true);
    });
  });

  it("displays checkpoint metadata, differentiates host vs caller key verification, and blocks >10,000 entries", async () => {
    vi.spyOn(
      kernelAuditProvenanceApi,
      "getLatestAuditCheckpoint"
    ).mockResolvedValue(SAMPLE_CHECKPOINT);
    const verifySpy = vi
      .spyOn(kernelAuditProvenanceApi, "verifyAuditCheckpoint")
      .mockResolvedValueOnce({
        is_valid: true,
        verified_entry_count: 2,
        failed_at_sequence: null,
        failure_code: null,
        failure_reason: null,
        verified_against_host_key: true,
        verification_scope: "host_configured_key",
      })
      .mockResolvedValueOnce({
        is_valid: true,
        verified_entry_count: 2,
        failed_at_sequence: null,
        failure_code: null,
        failure_reason: null,
        verified_against_host_key: false,
        verification_scope: "caller_supplied_key_only",
      });

    const wrapper = mount(SignedAuditCheckpointPanel);
    await flushPromises();

    const text = wrapper.text();
    expect(text).toContain("ECDSA-P256-SHA256");
    expect(text).toContain("kid-cadence-demo-2026-q4");
    expect(text).toContain("kernel.audit.primary");
    expect(text).toContain("14,820");
    expect(text).toContain("cadence-kernel-sealer@cadence.clinical");

    await wrapper
      .get('[data-testid="btn-open-checkpoint-verifier"]')
      .trigger("click");
    await flushPromises();

    await wrapper
      .get('[data-testid="verify-entries-json-input"]')
      .setValue('[{"sequence":1,"hash":"abc"},{"sequence":2,"hash":"def"}]');
    await wrapper
      .get('[data-testid="btn-submit-checkpoint-verify"]')
      .trigger("click");
    await flushPromises();

    expect(
      wrapper.get('[data-testid="checkpoint-trust-scope"]').text()
    ).toContain("host_configured_key");

    await wrapper
      .get('[data-testid="verify-public-pem-input"]')
      .setValue(
        "-----BEGIN PUBLIC KEY-----\nEXTERNAL\n-----END PUBLIC KEY-----"
      );
    await wrapper
      .get('[data-testid="btn-submit-checkpoint-verify"]')
      .trigger("click");
    await flushPromises();

    expect(
      wrapper.get('[data-testid="checkpoint-trust-scope"]').text()
    ).toContain("caller_supplied_key_only");
    expect(verifySpy).toHaveBeenCalledTimes(2);

    const huge = JSON.stringify(
      Array.from({ length: 10_001 }, (_, i) => ({ sequence: i + 1 }))
    );
    await wrapper
      .get('[data-testid="verify-entries-json-input"]')
      .setValue(huge);
    await wrapper
      .get('[data-testid="btn-submit-checkpoint-verify"]')
      .trigger("click");
    await flushPromises();

    expect(
      wrapper.get('[data-testid="checkpoint-verify-error"]').text()
    ).toMatch(/10,000-entry synchronous limit/);
    expect(verifySpy).toHaveBeenCalledTimes(2);
  });

  it("renders EmptyState on 404 and alert on 403 for latest checkpoint", async () => {
    vi.spyOn(
      kernelAuditProvenanceApi,
      "getLatestAuditCheckpoint"
    ).mockRejectedValueOnce({ status: 404, message: "Not found" });

    const emptyWrapper = mount(SignedAuditCheckpointPanel);
    await flushPromises();
    expect(
      emptyWrapper.find('[data-testid="checkpoint-empty-state"]').exists()
    ).toBe(true);

    clearAuditorQueryCache();
    vi.spyOn(
      kernelAuditProvenanceApi,
      "getLatestAuditCheckpoint"
    ).mockRejectedValueOnce({
      status: 403,
      data: { code: "K.Authorization.Denied", detail: "Scope not visible" },
    });

    const forbiddenWrapper = mount(SignedAuditCheckpointPanel);
    await flushPromises();
    expect(
      forbiddenWrapper
        .find('[data-testid="checkpoint-forbidden-alert"]')
        .exists()
    ).toBe(true);
  });
});
