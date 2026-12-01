import { describe, it, expect, vi, beforeEach } from "vitest";
import { mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import SignatureCaptureModal from "../../src/features/signatures/components/SignatureCaptureModal.vue";
import UpversioningImpactDrawer from "../../src/components/UpversioningImpactDrawer.vue";
import ReAuthModal from "../../src/components/shared/ReAuthModal.vue";
import { useCodingStore } from "../../src/stores/coding";

describe("ModalErrorAlert Retry Actions Across Overlays (#4523)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    document.body.innerHTML = "";
  });

  describe("SignatureCaptureModal.vue", () => {
    it("displays ModalErrorAlert on failure and re-invokes signature confirmation when Retry is clicked", async () => {
      let attemptCount = 0;
      const mockOnSign = vi.fn(async () => {
        attemptCount++;
        if (attemptCount === 1) {
          throw new Error("Network timeout during signature verification");
        }
        return { status: "SUCCESS" };
      });

      const mockSignatureService = {
        verifySignature: vi.fn(async () => ({
          sig_token: "mock-sig-token-123",
        })),
      };

      const wrapper = mount(SignatureCaptureModal, {
        props: {
          isOpen: true,
          username: "dr_smith",
          signerName: "Dr. Smith",
          actionUrl: "/api/v1/etmf/documents/doc-99/sign-off",
          onSign: mockOnSign,
        },
        global: {
          provide: {
            signatureService: mockSignatureService,
          },
        },
      });

      // Fill in required fields
      const vm = wrapper.vm as Record<string, any>;
      vm.password = "Secret123!"; // pragma: allowlist secret
      vm.meaningOfSigning = "Approved";
      vm.changeReason = "Approved Trial Master File document";

      // First attempt fails via mockOnSign
      await vm.confirm();

      expect(mockOnSign).toHaveBeenCalledTimes(1);
      expect(wrapper.find("#sig-error-msg").exists()).toBe(true);
      expect(wrapper.text()).toContain(
        "Signing failed: Network timeout during signature verification"
      );

      // Re-enter password for GxP safety check
      vm.password = "Secret123!"; // pragma: allowlist secret

      // Click Retry button in ModalErrorAlert
      const retryBtn = wrapper.find('[data-testid="modal-error-retry-btn"]');
      expect(retryBtn.exists()).toBe(true);
      await retryBtn.trigger("click");

      // Verify confirm action was re-invoked and succeeded
      expect(mockOnSign).toHaveBeenCalledTimes(2);
    });

    it("focuses #sig-password on Retry when password was wiped after step-up expiry without clobbering the error", async () => {
      const mockOnSign = vi
        .fn()
        .mockRejectedValueOnce(new Error("REAUTHENTICATION_REQUIRED"))
        .mockResolvedValueOnce({ kind: "signed", meaning: "approved" });

      const mockSignatureService = {
        verifySignature: vi.fn(async () => ({
          sig_token: "mock-sig-token-expired",
        })),
      };

      const wrapper = mount(SignatureCaptureModal, {
        attachTo: document.body,
        props: {
          isOpen: true,
          username: "dr_smith",
          signerName: "Dr. Smith", // deid-ignore
          meaning: "Responsibility",
          meanings: ["Approved", "Responsibility"],
          reasons: ["Investigator Certification", "APPROVAL"],
          actionUrl: "/api/v1/execution/forms/form-1/signatures",
          semanticAction: "execution.form.sign",
          onSign: mockOnSign,
        },
        global: {
          provide: {
            signatureService: mockSignatureService,
          },
        },
      });

      const meaningOptions = wrapper
        .findAll("#sig-meaning option")
        .map((o) => o.text());
      expect(meaningOptions).toEqual(["Approved", "Responsibility"]);
      expect(
        (wrapper.vm as Record<string, any>).availableReasons
      ).not.toContain("APPROVAL");

      await wrapper.find("#sig-password").setValue("Secret123!"); // pragma: allowlist secret
      await wrapper
        .find("#sig-change-reason")
        .setValue("Investigator Certification");
      await wrapper.find("#btn-confirm-sig").trigger("click");
      await wrapper.vm.$nextTick();

      expect(wrapper.vm.password).toBe("");
      expect(wrapper.find("#sig-error-msg").text()).toContain(
        "Identity verification expired or invalid"
      );

      // Clicking Retry while password is empty focuses #sig-password and preserves the actionable error
      const retryBtn = wrapper.find('[data-testid="modal-error-retry-btn"]');
      await retryBtn.trigger("click");

      expect(document.activeElement?.id).toBe("sig-password");
      expect(mockOnSign).toHaveBeenCalledTimes(1);
      expect(wrapper.find("#sig-error-msg").text()).toContain(
        "Identity verification expired or invalid"
      );

      // Entering password and clicking Retry completes the signature
      await wrapper.find("#sig-password").setValue("Secret123!"); // pragma: allowlist secret
      await retryBtn.trigger("click");
      await wrapper.vm.$nextTick();

      expect(mockOnSign).toHaveBeenCalledTimes(2);
      expect(wrapper.emitted("success")).toBeTruthy();
      wrapper.unmount();
    });

    it("guards against failed onSign outcome objects without emitting success", async () => {
      const mockOnSign = vi.fn(async () => ({
        kind: "denied",
        message: "You are not authorised to sign this form.",
      }));

      const mockSignatureService = {
        verifySignature: vi.fn(async () => ({
          sig_token: "mock-sig-token-403",
        })),
      };

      const wrapper = mount(SignatureCaptureModal, {
        props: {
          isOpen: true,
          username: "dr_smith",
          actionUrl: "/api/v1/execution/forms/form-1/signatures",
          semanticAction: "execution.form.sign",
          onSign: mockOnSign,
        },
        global: {
          provide: {
            signatureService: mockSignatureService,
          },
        },
      });

      const vm = wrapper.vm as Record<string, any>;
      vm.password = "Secret123!"; // pragma: allowlist secret
      vm.meaningOfSigning = "Approved";
      vm.changeReason = "Investigator Certification";
      await vm.confirm();

      expect(wrapper.emitted("success")).toBeUndefined();
      expect(wrapper.find("#sig-error-msg").text()).toContain(
        "You are not authorised to sign this form."
      );
    });
  });

  describe("UpversioningImpactDrawer.vue", () => {
    it("displays ModalErrorAlert when analysis fails and re-triggers delta engine on Retry click", async () => {
      const codingStore = useCodingStore();
      codingStore.impactAnalysis.isOpen = true;
      codingStore.impactAnalysis.error =
        "Upversioning Delta Engine API unreachable";

      const runAnalysisSpy = vi
        .spyOn(codingStore, "runImpactAnalysis")
        .mockResolvedValue(undefined as never);

      const wrapper = mount(UpversioningImpactDrawer);

      expect(wrapper.find(".modal-error-alert").exists()).toBe(true);
      expect(wrapper.text()).toContain(
        "Upversioning Delta Engine API unreachable"
      );

      runAnalysisSpy.mockClear();

      const retryBtn = wrapper.find('[data-testid="modal-error-retry-btn"]');
      expect(retryBtn.exists()).toBe(true);
      expect(retryBtn.text()).toBe("Attempt Again");

      await retryBtn.trigger("click");

      expect(runAnalysisSpy).toHaveBeenCalledTimes(1);
    });
  });

  describe("ReAuthModal.vue", () => {
    it("displays ModalErrorAlert when re-authentication fails and re-emits confirm on Retry click", async () => {
      const wrapper = mount(ReAuthModal, {
        props: {
          isOpen: true,
          errorMessage: "Re-authentication failed: Invalid password",
        },
      });

      expect(wrapper.find(".modal-error-alert").exists()).toBe(true);
      expect(wrapper.text()).toContain(
        "Re-authentication failed: Invalid password"
      );

      // Set credential
      wrapper.vm.credentialVal = "ValidPass123";

      const retryBtn = wrapper.find('[data-testid="modal-error-retry-btn"]');
      expect(retryBtn.exists()).toBe(true);
      await retryBtn.trigger("click");

      expect(wrapper.emitted("confirm")).toBeTruthy();
      expect(wrapper.emitted("confirm")?.[0][0]).toEqual({
        credential: "ValidPass123",
        signing_reason: "APPROVAL",
      });
    });
  });
});
