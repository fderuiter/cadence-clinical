import { describe, it, expect, vi, beforeEach } from "vitest";
import { mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import SignatureCaptureModal from "../src/components/SignatureCaptureModal.vue";
import {
  CANONICAL_ATTESTATION_MEANINGS,
  DEFAULT_MEANINGS,
  DEFAULT_REASONS,
} from "../src/features/signatures/components/SignatureCaptureModal.vue";
import { etmfService } from "../src/api/etmf";
import { requestStepUpSignature } from "../src/api/signatureVerification";

vi.mock("../src/api/signatureVerification", () => ({
  requestStepUpSignature: vi.fn(),
}));

// Mock the eTMF API client (lazy-loaded only when `onSign` is omitted)
vi.mock("../src/api/etmf", () => {
  return {
    etmfService: {
      signDocument: vi.fn(),
    },
  };
});

describe("SignatureCaptureModal and eTMF Sign-off Flow", () => {
  let pinia;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    vi.clearAllMocks();
  });

  it("does not render when isOpen is false", () => {
    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: false,
        username: "fderuiter",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    expect(wrapper.find("#signature-capture-modal").exists()).toBe(false);
  });

  it("renders with standard input fields and controls when isOpen is true", () => {
    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        signerName: "Frederick de Ruiter",
        role: "PI",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    expect(wrapper.find("#signature-capture-modal").exists()).toBe(true);
    expect(wrapper.find("#sig-username").element.value).toBe("fderuiter");
    expect(wrapper.find("#sig-signer-name").element.value).toBe(
      "Frederick de Ruiter"
    );
    expect(wrapper.find("#sig-role").element.value).toBe("PI");
    expect(wrapper.find("#sig-password").exists()).toBe(true);
    expect(wrapper.find("#sig-totp").exists()).toBe(true);
    expect(wrapper.find("#sig-meaning").exists()).toBe(true);
    expect(wrapper.find("#sig-change-reason").exists()).toBe(true);
    expect(wrapper.find("#sig-reason").exists()).toBe(false);
    expect(
      wrapper.findAll("#sig-meaning option").map((o) => o.element.value)
    ).toEqual(DEFAULT_MEANINGS);
    expect(CANONICAL_ATTESTATION_MEANINGS).toEqual([
      "Authored",
      "Reviewed",
      "Approved",
      "Verified",
      "Responsibility",
      "Consented",
      "Withdrawn",
    ]);
    for (const r of DEFAULT_REASONS) {
      expect(r.trim().length).toBeGreaterThanOrEqual(10);
    }
    expect(DEFAULT_REASONS).not.toContain("AUTHOR");
    expect(DEFAULT_REASONS).not.toContain("REVIEW");
    expect(DEFAULT_REASONS).not.toContain("APPROVAL");
    expect(DEFAULT_REASONS).not.toContain("DATA_LOCK");
    expect(wrapper.find("#btn-cancel-sig").exists()).toBe(true);
    expect(wrapper.find("#btn-confirm-sig").exists()).toBe(true);
  });

  it("validates #sig-change-reason minimum 10 characters before clearing password or calling step-up verification", async () => {
    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        signerName: "Frederick de Ruiter", // deid-ignore
        role: "PI",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    await wrapper.find("#sig-password").setValue("ValidPassword123!"); // pragma: allowlist secret
    await wrapper.find("#sig-totp").setValue("654321");
    await wrapper.find("#sig-change-reason").setValue("Too short");
    await wrapper.find("#btn-confirm-sig").trigger("click");
    await wrapper.vm.$nextTick();

    expect(wrapper.find("#sig-error-msg").exists()).toBe(true);
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Reason for change must be at least 10 characters."
    );
    expect(wrapper.vm.password).toBe("ValidPassword123!");
    expect(wrapper.vm.totp).toBe("654321");
    expect(requestStepUpSignature).not.toHaveBeenCalled();
  });

  it("captures 21 CFR Part 11 signature with Signer Name, Role (Subject), Meaning ('Consented'), and Reason for Change ('I agree to participate')", async () => {
    requestStepUpSignature.mockResolvedValue({
      sig_token: "mock-econsent-token",
    });

    const mockOnSign = vi.fn().mockResolvedValue({
      id: "consent-rec-1",
      status: "SIGNED",
      sha256_hash: "mock-sha256-checksum",
    });

    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "participant.cadence101",
        signerName: "Jane Doe", // deid-ignore
        role: "Subject",
        meaning: "Consented",
        actionUrl: "/api/v1/econsent/templates/tpl-1/capture-consent",
        onSign: mockOnSign,
      },
      global: {
        plugins: [pinia],
      },
    });

    await wrapper.find("#sig-signer-name").setValue("Jane Doe, Subject"); // deid-ignore
    await wrapper.find("#sig-role").setValue("Subject");
    await wrapper.find("#sig-password").setValue("ParticipantSecret123!"); // pragma: allowlist secret
    await wrapper.find("#sig-change-reason").setValue("I agree to participate");
    await wrapper.vm.$nextTick();

    await wrapper.find("#btn-confirm-sig").trigger("click");

    await new Promise((resolve) => setTimeout(resolve, 50));
    await wrapper.vm.$nextTick();

    expect(mockOnSign).toHaveBeenCalledWith(
      "mock-econsent-token",
      "I agree to participate",
      expect.objectContaining({
        signerName: "Jane Doe, Subject", // deid-ignore
        signerRole: "Subject",
        meaningOfSigning: "Consented",
        changeReason: "I agree to participate",
      })
    );
    expect(wrapper.emitted("success")).toBeTruthy();
  });

  it("triggers verifySignature and signDocument on happy path, emits success, and clears credentials", async () => {
    // Mock API success responses
    requestStepUpSignature.mockResolvedValue({
      sig_token: "mock-tmf-signature-token",
    });

    const mockManifestation = {
      signer_id: "fderuiter",
      timestamp: "2026-07-28T12:00:00Z",
      signing_reason: "APPROVAL",
      ip_address: "127.0.0.1",
      sha256_hash: "mock-sha256-hash",
      signature: "mock-signature-base64",
    };

    etmfService.signDocument.mockResolvedValue({
      id: "doc-123",
      status: "SIGNED",
      signature_manifestation: mockManifestation,
    });

    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    // Enter details
    await wrapper.find("#sig-password").setValue("valid_password"); // pragma: allowlist secret
    await wrapper.find("#sig-totp").setValue("123456");
    await wrapper.find("#sig-meaning").setValue("Approved");
    await wrapper
      .find("#sig-change-reason")
      .setValue("Approved document for Trial Master File filing");
    await wrapper.vm.$nextTick();

    // Click confirm
    await wrapper.find("#btn-confirm-sig").trigger("click");

    // Verify step-up verification call
    expect(requestStepUpSignature).toHaveBeenCalledWith({
      username: "fderuiter",
      password: "valid_password", // pragma: allowlist secret
      totp: "123456",
      action: "/api/v1/etmf/documents/doc-123/sign-off",
    });

    // Wait for async calls to finish
    await new Promise((resolve) => setTimeout(resolve, 50));
    await wrapper.vm.$nextTick();

    // Verify signDocument call
    expect(etmfService.signDocument).toHaveBeenCalledWith(
      "doc-123",
      { signingReason: "APPROVAL" },
      {
        changeReason: "Approved document for Trial Master File filing",
        sigToken: "mock-tmf-signature-token",
      }
    );

    // Verify credentials are cleared
    expect(wrapper.vm.password).toBe("");
    expect(wrapper.vm.totp).toBe("");

    // Verify success event emitted with manifestation info
    expect(wrapper.emitted("success")).toBeTruthy();
    expect(wrapper.emitted("success")[0][0]).toEqual({
      id: "doc-123",
      status: "SIGNED",
      signature_manifestation: mockManifestation,
    });
  });

  it("handles cancel button cleanly by clearing fields and emitting cancel", async () => {
    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    await wrapper.find("#sig-password").setValue("some_pwd"); // pragma: allowlist secret
    await wrapper.find("#sig-totp").setValue("654321");

    await wrapper.find("#btn-cancel-sig").trigger("click");

    expect(wrapper.vm.password).toBe("");
    expect(wrapper.vm.totp).toBe("");
    expect(wrapper.emitted("cancel")).toBeTruthy();
  });

  it("maps ROLE_INSUFFICIENT error correctly to a clear message and wipes credentials", async () => {
    // Mock step-up verification failure with ROLE_INSUFFICIENT
    requestStepUpSignature.mockRejectedValue({
      response: {
        status: 403,
        data: {
          detail: "ROLE_INSUFFICIENT",
        },
      },
    });

    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        meanings: CANONICAL_ATTESTATION_MEANINGS,
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });
    await wrapper.vm.$nextTick();

    await wrapper.find("#sig-password").setValue("admin123"); // pragma: allowlist secret
    await wrapper.find("#sig-meaning").setValue("Verified");
    await wrapper
      .find("#sig-change-reason")
      .setValue("Clinical quality control verification complete");
    await wrapper.vm.$nextTick();

    await wrapper.find("#btn-confirm-sig").trigger("click");

    await new Promise((resolve) => setTimeout(resolve, 50));
    await wrapper.vm.$nextTick();

    expect(wrapper.find("#sig-error-msg").exists()).toBe(true);
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Forbidden: Your role does not possess permissions to sign documents"
    );

    // Credentials must be wiped
    expect(wrapper.vm.password).toBe("");
  });

  it("maps expired/invalid step-up token error correctly to a clear message and wipes credentials", async () => {
    // Mock step-up verification success but signDocument failing on REAUTHENTICATION_REQUIRED (expired token)
    requestStepUpSignature.mockResolvedValue({
      sig_token: "expired-token",
    });

    etmfService.signDocument.mockRejectedValue({
      response: {
        status: 401,
        data: {
          detail: "REAUTHENTICATION_REQUIRED",
        },
      },
    });

    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });
    await wrapper.vm.$nextTick();

    await wrapper.find("#sig-password").setValue("somepassword"); // pragma: allowlist secret
    await wrapper.find("#sig-meaning").setValue("Reviewed");
    await wrapper
      .find("#sig-change-reason")
      .setValue("Reviewed document prior to Trial Master File lock");
    await wrapper.vm.$nextTick();

    await wrapper.find("#btn-confirm-sig").trigger("click");

    await new Promise((resolve) => setTimeout(resolve, 50));
    await wrapper.vm.$nextTick();

    expect(wrapper.find("#sig-error-msg").exists()).toBe(true);
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Identity verification expired or invalid. Please try again."
    );

    // Credentials must be wiped
    expect(wrapper.vm.password).toBe("");
  });

  it("maps invalid credentials error correctly to a clear message and wipes credentials", async () => {
    // Mock step-up verification failure with 401 Invalid credentials
    requestStepUpSignature.mockRejectedValue({
      response: {
        status: 401,
        data: {
          detail: "Invalid credentials",
        },
      },
    });

    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        meanings: CANONICAL_ATTESTATION_MEANINGS,
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });
    await wrapper.vm.$nextTick();

    await wrapper.find("#sig-password").setValue("wrongpassword"); // pragma: allowlist secret
    await wrapper.find("#sig-meaning").setValue("Authored");
    await wrapper
      .find("#sig-change-reason")
      .setValue("Authoring verification for clinical document");
    await wrapper.vm.$nextTick();

    await wrapper.find("#btn-confirm-sig").trigger("click");

    await new Promise((resolve) => setTimeout(resolve, 50));
    await wrapper.vm.$nextTick();

    expect(wrapper.find("#sig-error-msg").exists()).toBe(true);
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Identity verification failed: Invalid credentials."
    );

    // Credentials must be wiped
    expect(wrapper.vm.password).toBe("");
  });

  it("passes WCAG 2.1 AA accessibility audit with zero violations", async () => {
    const wrapper = mount(SignatureCaptureModal, {
      props: {
        isOpen: true,
        username: "fderuiter",
        actionUrl: "/api/v1/etmf/documents/doc-123/sign-off",
      },
      global: {
        plugins: [pinia],
      },
    });

    await expect(wrapper).toBeAccessible();
  });
});
