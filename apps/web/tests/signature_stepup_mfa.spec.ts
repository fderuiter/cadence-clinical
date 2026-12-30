import { describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import {
  ClinicalSignatureModal,
  normalizeSigningMeanings,
  type Part11AttestationContext,
} from "ui";

function buildAttestation(): Part11AttestationContext {
  return {
    recordTitle: "eCRF Form F-9",
    recordType: "Electronic CRF",
    recordVersion: "v1.0",
    recordScope: "STUDY-101 · Site 01",
    siteTimezone: "America/New_York",
    authenticatedSigner: {
      fullName: "Dr. Elena Vance",
      username: "evance",
    },
    verifiedRole: "Investigator",
    meaningOptions: normalizeSigningMeanings(["DATA_LOCK", "CLINICAL_QC"]),
  };
}

describe("21 CFR Part 11 All-Role Step-Up MFA UI Enforcement (WORK-NFR-702)", () => {
  it("blocks submission when requireTotp is true and TOTP is missing or not 6 digits", async () => {
    const onSubmit = vi.fn();
    const wrapper = mount(ClinicalSignatureModal, {
      props: {
        isOpen: true,
        title: "Apply Part 11 Electronic Signature",
        attestation: buildAttestation(),
        requireTotp: true,
        onSubmit,
      },
      global: {
        stubs: {
          Teleport: true,
        },
      },
    });

    await wrapper.find("#sig-reason").setValue("DATA_LOCK");
    await wrapper.find("#sig-password").setValue("clinical-password-123");
    await wrapper.find("#sig-totp").setValue("12345");
    await wrapper.find("#btn-confirm-sig").trigger("click");

    expect(onSubmit).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("6-digit authenticator code");

    await wrapper.find("#sig-totp").setValue("654321");
    await wrapper.find("#btn-confirm-sig").trigger("click");

    expect(onSubmit).toHaveBeenCalledTimes(1);
    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({
        password: "clinical-password-123", // pragma: allowlist secret
        totp: "654321",
      })
    );
  });

  it("strips non-digit characters from TOTP input and marks field required when requireTotp is true", async () => {
    const wrapper = mount(ClinicalSignatureModal, {
      props: {
        isOpen: true,
        attestation: buildAttestation(),
        requireTotp: true,
      },
      global: {
        stubs: {
          Teleport: true,
        },
      },
    });

    const totpInput = wrapper.find("#sig-totp");
    expect(totpInput.attributes("aria-required")).toBe("true");
    expect(wrapper.text()).toContain("MFA / 6-digit TOTP code (Required)");

    await totpInput.setValue("12a-34b56");
    expect((totpInput.element as HTMLInputElement).value).toBe("123456");
  });
});
