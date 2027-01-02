import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { clearAuditorQueryCache } from "../../composables/useAuditorQueries";
import {
  kernelAuditProvenanceApi,
  type KernelLegalHold,
} from "../../composables/useKernelProvenanceQueries";
import { useAuthStore } from "../../stores/auth.js";
import LegalHoldsGovernancePanel from "./LegalHoldsGovernancePanel.vue";

const BASE_HOLD: KernelLegalHold = {
  hold_id: "0195a8f1-1001-7a10-8001-000000000001",
  tenant_id: "00000000-0000-0000-0000-000000000001",
  scope: "Study",
  scope_key: "ONC-2026-041",
  status: "Active",
  reason: "Initial baseline hold",
  placed_by: "Dr. Elena Vance",
  placed_at_utc: "2026-11-02T14:20:00Z",
  released_by: null,
  released_at_utc: null,
  release_reason: null,
};

function createMockSignatureService() {
  return {
    verifySignature: vi.fn().mockResolvedValue({ sig_token: "sig-tok-part11" }),
    signDocument: vi.fn(),
  };
}

async function confirmSignature(wrapper: ReturnType<typeof mount>) {
  await wrapper.get("#sig-reason").setValue("APPROVE");
  await wrapper.get("#sig-password").setValue("CorrectHorseBatteryStaple!");
  await wrapper.get("#btn-confirm-sig").trigger("click");
  await flushPromises();
}

describe("PlaceLegalHoldModal idempotency lifecycle", () => {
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

  it("reuses the idempotency key on retry of one submission and sends a new key when placing again after release with the same reason", async () => {
    const holdsState: KernelLegalHold[] = [{ ...BASE_HOLD }];
    let nextHoldSeq = 2;

    vi.spyOn(kernelAuditProvenanceApi, "listLegalHolds").mockImplementation(
      async (includeReleased) =>
        includeReleased
          ? [...holdsState]
          : holdsState.filter((h) => h.status === "Active")
    );
    vi.spyOn(
      kernelAuditProvenanceApi,
      "listDispositionDecisions"
    ).mockResolvedValue([]);
    vi.spyOn(
      kernelAuditProvenanceApi,
      "checkLegalHoldCapabilities"
    ).mockResolvedValue({
      canPlace: true,
      canRelease: true,
      placeReason: "",
      releaseReason: "",
    });

    let failFirstPlaceAttempt = true;
    const placeSpy = vi
      .spyOn(kernelAuditProvenanceApi, "placeLegalHold")
      .mockImplementation(async (input) => {
        if (failFirstPlaceAttempt) {
          failFirstPlaceAttempt = false;
          throw new Error("Transient gateway timeout");
        }
        const created: KernelLegalHold = {
          hold_id: `0195a8f1-999${nextHoldSeq++}-7a10-8001-000000000099`,
          tenant_id: BASE_HOLD.tenant_id,
          scope: input.scope,
          scope_key: input.scopeKey,
          status: "Active",
          reason: input.reason,
          placed_by: "Dr. Elena Vance",
          placed_at_utc: "2026-12-15T10:00:00Z",
          released_by: null,
          released_at_utc: null,
          release_reason: null,
        };
        holdsState.unshift(created);
        return created;
      });

    const releaseSpy = vi
      .spyOn(kernelAuditProvenanceApi, "releaseLegalHold")
      .mockImplementation(async (input) => {
        const target = holdsState.find((h) => h.hold_id === input.holdId);
        if (!target) {
          throw new Error("Hold not found");
        }
        target.status = "Released";
        target.released_by = "Dr. Elena Vance";
        target.released_at_utc = "2026-12-15T11:00:00Z";
        target.release_reason = input.reason;
        return { ...target };
      });

    const wrapper = mount(LegalHoldsGovernancePanel, {
      global: {
        provide: { signatureService: createMockSignatureService() },
      },
    });
    await flushPromises();

    // 1. Place a hold: first attempt fails transiently, retry reuses the same key and succeeds.
    await wrapper.get('[data-testid="btn-place-legal-hold"]').trigger("click");
    await wrapper
      .get('[data-testid="place-hold-scope-key-input"]')
      .setValue("ONC-2026-099");
    await wrapper
      .get('[data-testid="place-hold-reason-input"]')
      .setValue("FDA BIMO inspection hold");
    await wrapper
      .get('[data-testid="btn-continue-place-sign"]')
      .trigger("click");
    await flushPromises();

    await confirmSignature(wrapper);
    // Retry the same submission inside the still-open signature modal.
    await wrapper.get("#sig-password").setValue("CorrectHorseBatteryStaple!");
    await wrapper.get("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(placeSpy).toHaveBeenCalledTimes(2);
    const firstKey = placeSpy.mock.calls[0]?.[0]?.idempotencyKey;
    const retryKey = placeSpy.mock.calls[1]?.[0]?.idempotencyKey;
    expect(firstKey).toBeTruthy();
    expect(retryKey).toBe(firstKey);

    const firstPlacedHoldId = holdsState[0]?.hold_id;
    expect(firstPlacedHoldId).toBeTruthy();

    // 2. Release the placed hold.
    await wrapper
      .get(`[data-testid="btn-release-hold-${firstPlacedHoldId}"]`)
      .trigger("click");
    await wrapper
      .get('[data-testid="release-hold-reason-input"]')
      .setValue("Inspection closed");
    await wrapper
      .get('[data-testid="btn-continue-release-sign"]')
      .trigger("click");
    await flushPromises();
    await confirmSignature(wrapper);

    expect(releaseSpy).toHaveBeenCalledTimes(1);

    // 3. Place again on the exact same scope, scopeKey, and reason -> MUST send a distinct key.
    await wrapper.get('[data-testid="btn-place-legal-hold"]').trigger("click");
    await wrapper
      .get('[data-testid="place-hold-scope-key-input"]')
      .setValue("ONC-2026-099");
    await wrapper
      .get('[data-testid="place-hold-reason-input"]')
      .setValue("FDA BIMO inspection hold");
    await wrapper
      .get('[data-testid="btn-continue-place-sign"]')
      .trigger("click");
    await flushPromises();
    await confirmSignature(wrapper);

    expect(placeSpy).toHaveBeenCalledTimes(3);
    const secondSubmissionKey = placeSpy.mock.calls[2]?.[0]?.idempotencyKey;
    expect(secondSubmissionKey).toBeTruthy();
    expect(secondSubmissionKey).not.toBe(firstKey);
  });
});
