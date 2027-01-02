import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { clearAuditorQueryCache } from "../../composables/useAuditorQueries";
import { kernelAuditProvenanceApi } from "../../composables/useKernelProvenanceQueries";
import { useAuthStore } from "../../stores/auth.js";
import LegalHoldsGovernancePanel from "./LegalHoldsGovernancePanel.vue";

const ACTIVE_HOLD = {
  hold_id: "0195a8f1-1001-7a10-8001-000000000001",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  scope: "Study",
  scope_key: "ONC-2026-041",
  status: "Active",
  reason: "FDA BIMO inspection hold",
  placed_by: "Dr. Elena Vance",
  placed_at_utc: "2026-11-02T14:20:00Z",
  released_by: null,
  released_at_utc: null,
  release_reason: null,
};

const RELEASED_HOLD = {
  hold_id: "0195a8f1-1003-7a10-8003-000000000003",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  scope: "Study",
  scope_key: "CARD-2025-019",
  status: "Released",
  reason: "Archival retention review complete",
  placed_by: "Sarah Jenkins",
  placed_at_utc: "2026-08-04T16:40:00Z",
  released_by: "Dr. Elena Vance",
  released_at_utc: "2026-10-01T11:30:00Z",
  release_reason: "Retention review sign-off archived",
};

const SAMPLE_DISPOSITION = {
  decision_id: "0195a8f2-2001-7b20-8001-000000000001",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  scope: "Study",
  scope_key: "ONC-2026-041",
  record_class: "eCRF-Audit",
  operation: "Purge Expired",
  decision: "Blocked — Active Legal Hold",
  reason: "FDA BIMO inspection hold",
  actor_id: "System Retention Job",
  decided_at_utc: "2026-12-14T02:00:00Z",
  hold_summary_json: JSON.stringify([
    {
      scope: "Study",
      scope_key: "ONC-2026-041",
      status: "Active",
      reason: "FDA BIMO inspection hold",
      placed_by: "Dr. Elena Vance",
    },
  ]),
};

function createMockSignatureService() {
  return {
    verifySignature: vi.fn().mockResolvedValue({ sig_token: "sig-tok-part11" }),
    signDocument: vi.fn(),
  };
}

describe("LegalHoldsGovernancePanel", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    const authStore = useAuthStore() as { user?: Record<string, unknown> };
    authStore.user = {
      username: "qa-custodian",
      full_name: "Dr. Elena Vance",
      roles: ["super_admin"],
    };
    clearAuditorQueryCache();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    clearAuditorQueryCache();
    vi.restoreAllMocks();
  });

  it("gates legal hold mutations for read-only auditors while allowing history filtering and provenance inspection", async () => {
    const listSpy = vi
      .spyOn(kernelAuditProvenanceApi, "listLegalHolds")
      .mockImplementation(async (includeReleased) =>
        includeReleased ? [ACTIVE_HOLD, RELEASED_HOLD] : [ACTIVE_HOLD]
      );
    vi.spyOn(
      kernelAuditProvenanceApi,
      "listDispositionDecisions"
    ).mockResolvedValue([SAMPLE_DISPOSITION]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "checkLegalHoldCapabilities"
    ).mockResolvedValue({
      canPlace: false,
      canRelease: false,
      placeReason: "Requires QA custodian governance authority.",
      releaseReason: "Requires QA custodian governance authority.",
    });

    const wrapper = mount(LegalHoldsGovernancePanel, {
      global: {
        provide: { signatureService: createMockSignatureService() },
      },
    });
    await flushPromises();

    expect(
      wrapper.get('[data-testid="btn-place-legal-hold"]').attributes("disabled")
    ).toBeDefined();
    expect(
      wrapper
        .get(`[data-testid="btn-release-hold-${ACTIVE_HOLD.hold_id}"]`)
        .attributes("disabled")
    ).toBeDefined();

    await wrapper.get('[data-testid="toggle-released-holds"]').setValue(true);
    await flushPromises();
    expect(listSpy).toHaveBeenCalledWith(true);
    expect(wrapper.text()).toContain("CARD-2025-019");

    await wrapper
      .get(`[data-testid="btn-inspect-hold-${SAMPLE_DISPOSITION.decision_id}"]`)
      .trigger("click");
    await flushPromises();
    expect(
      wrapper.find('[data-testid="disposition-provenance-drawer"]').exists()
    ).toBe(true);
    expect(
      wrapper.get('[data-testid="disposition-parsed-holds"]').text()
    ).toContain("Dr. Elena Vance");
  });

  it("allows QA custodians to place and release holds via Part 11 signature modal and surfaces 409 ProblemDetails errors", async () => {
    vi.spyOn(kernelAuditProvenanceApi, "listLegalHolds").mockResolvedValue([
      ACTIVE_HOLD,
    ]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "listDispositionDecisions"
    ).mockResolvedValue([SAMPLE_DISPOSITION]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "checkLegalHoldCapabilities"
    ).mockResolvedValue({
      canPlace: true,
      canRelease: true,
      placeReason: "",
      releaseReason: "",
    });
    const placeSpy = vi
      .spyOn(kernelAuditProvenanceApi, "placeLegalHold")
      .mockResolvedValue({
        ...ACTIVE_HOLD,
        hold_id: "0195a8f1-9999-7a10-8001-000000000099",
        scope_key: "ONC-2026-099",
      });
    const releaseSpy = vi
      .spyOn(kernelAuditProvenanceApi, "releaseLegalHold")
      .mockRejectedValue({
        status: 409,
        data: { code: "K.LegalHold.AlreadyReleased" },
      });

    const wrapper = mount(LegalHoldsGovernancePanel, {
      global: {
        provide: { signatureService: createMockSignatureService() },
      },
    });
    await flushPromises();

    await wrapper.get('[data-testid="btn-place-legal-hold"]').trigger("click");
    await wrapper
      .get('[data-testid="place-hold-scope-key-input"]')
      .setValue("ONC-2026-099");
    await wrapper
      .get('[data-testid="place-hold-reason-input"]')
      .setValue("Sponsor QA audit preservation");
    await wrapper
      .get('[data-testid="btn-continue-place-sign"]')
      .trigger("click");
    await flushPromises();

    await wrapper.get("#sig-reason").setValue("APPROVE");
    await wrapper.get("#sig-password").setValue("CorrectHorseBatteryStaple!");
    await wrapper.get("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(placeSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        scope: "Study",
        scopeKey: "ONC-2026-099",
        reason: "Sponsor QA audit preservation",
        sigToken: "sig-tok-part11",
      })
    );

    await wrapper
      .get(`[data-testid="btn-release-hold-${ACTIVE_HOLD.hold_id}"]`)
      .trigger("click");
    await wrapper
      .get('[data-testid="release-hold-reason-input"]')
      .setValue("Inquiry closed");
    await wrapper
      .get('[data-testid="btn-continue-release-sign"]')
      .trigger("click");
    await flushPromises();

    await wrapper.get("#sig-reason").setValue("APPROVE");
    await wrapper.get("#sig-password").setValue("CorrectHorseBatteryStaple!");
    await wrapper.get("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(releaseSpy).toHaveBeenCalledTimes(1);
    expect(
      wrapper.get('[data-testid="legal-hold-mutation-error"]').text()
    ).toMatch(/already been released/i);
  });
});
