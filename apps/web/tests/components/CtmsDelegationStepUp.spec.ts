import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ctmsApi } from "../../src/api/ctmsApi";
import CtmsDelegationSection from "../../src/components/clinical/CtmsDelegationSection.vue";
import { useAuthStore } from "../../src/stores/auth";
import { signInAs } from "../helpers/signIn.js";
import {
  SIGNER_CODE,
  SIGNER_PASSWORD,
  mockStepUpRequiringCode,
  submitSignatureModal,
} from "../helpers/signatureModal";

describe("CtmsDelegationSection 21 CFR Part 11 step-up signatures", () => {
  beforeEach(() => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    setActivePinia(createPinia());
    signInAs(useAuthStore(), ["Principal Investigator"], {
      username: "pi_chen",
    });

    vi.spyOn(ctmsApi, "getSiteDoaLog").mockResolvedValue({
      site_id: "SITE-101",
      pi_name: "Dr. Evelyn Chen",
      delegated_staff: [
        {
          record_id: "doa-rec-101",
          site_id: "SITE-101",
          staff_user_id: "crc_jordan",
          staff_name: "Jordan Lee",
          role: "CRC",
          task_codes: ["CRF_DATA_ENTRY"],
          start_date: "2026-10-01",
          end_date: null,
          is_active: true,
          signed_off: false,
          status: "PENDING_PI_SIGNATURE",
        },
      ],
      audit_history: [],
    } as never);
  });

  afterEach(() => {
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  async function mountLoadedLog() {
    const wrapper = mount(CtmsDelegationSection, {
      props: { studyCode: "CADENCE-101", siteId: "SITE-101" },
    });
    await flushPromises();
    await wrapper.find("#delegation-scope-form").trigger("submit");
    await flushPromises();
    return wrapper;
  }

  it("sends the one-time code for PI sign-off, and signs nothing when it is missing", async () => {
    const stepUp = mockStepUpRequiringCode("sig-doa-signoff-token");
    const signOff = vi.spyOn(ctmsApi, "signOffDelegation").mockResolvedValue({
      record_id: "doa-rec-101",
      status: "ACTIVE",
      signed_off: true,
    } as never);
    const reason = "I attest CRC qualifications and GCP training are verified.";

    const wrapper = await mountLoadedLog();
    await wrapper.find("#btn-doa-signoff-doa-rec-101").trigger("click");
    await flushPromises();

    // The signing dialog cannot open until the attestation is written
    expect(
      wrapper.find("#btn-confirm-doa-signoff").attributes("disabled")
    ).toBeDefined();
    await wrapper.find("#doa-signoff-reason").setValue(reason);
    await wrapper.find("#btn-confirm-doa-signoff").trigger("click");
    await flushPromises();

    await submitSignatureModal(wrapper);
    expect(stepUp).toHaveBeenLastCalledWith(
      expect.objectContaining({ totp: null })
    );
    expect(signOff).not.toHaveBeenCalled();
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Identity verification failed"
    );

    await submitSignatureModal(wrapper, ` ${SIGNER_CODE} `);
    expect(stepUp).toHaveBeenLastCalledWith({
      username: "pi_chen",
      password: SIGNER_PASSWORD,
      totp: SIGNER_CODE,
      action: "/api/v1/ctms/doa/sign-off",
      semanticAction: "ctms.doa.sign_off",
    });
    expect(signOff).toHaveBeenCalledExactlyOnceWith(
      { record_id: "doa-rec-101", reason_for_change: reason },
      reason,
      "sig-doa-signoff-token"
    );
    expect(wrapper.find("#signature-capture-modal").exists()).toBe(false);
  });

  it("sends the one-time code for the DoA PDF export, and exports nothing when it is missing", async () => {
    const stepUp = mockStepUpRequiringCode("sig-doa-export-token");
    const pdfBlob = new Blob(["%PDF-1.4 demo"], { type: "application/pdf" });
    const exportPdf = vi
      .spyOn(ctmsApi, "exportSiteDoaPdf")
      .mockResolvedValue(pdfBlob);
    const createObjectUrlSpy = vi
      .spyOn(URL, "createObjectURL")
      .mockReturnValue("blob:doa-pdf");
    const revokeObjectUrlSpy = vi
      .spyOn(URL, "revokeObjectURL")
      .mockImplementation(() => {});

    const wrapper = await mountLoadedLog();
    await wrapper.find("#btn-export-doa-pdf").trigger("click");
    await flushPromises();

    await submitSignatureModal(wrapper);
    expect(stepUp).toHaveBeenLastCalledWith(
      expect.objectContaining({ totp: null })
    );
    expect(exportPdf).not.toHaveBeenCalled();
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Identity verification failed"
    );

    await submitSignatureModal(wrapper, SIGNER_CODE);
    expect(stepUp).toHaveBeenLastCalledWith({
      username: "pi_chen",
      password: SIGNER_PASSWORD,
      totp: SIGNER_CODE,
      action: "/api/v1/ctms/doa/sites/SITE-101/export-pdf",
      semanticAction: "ctms.doa.export_pdf",
    });
    expect(exportPdf).toHaveBeenCalledExactlyOnceWith(
      "SITE-101",
      "sig-doa-export-token"
    );
    expect(createObjectUrlSpy).toHaveBeenCalledWith(pdfBlob);
    expect(revokeObjectUrlSpy).toHaveBeenCalledWith("blob:doa-pdf");
    expect(wrapper.find("#signature-capture-modal").exists()).toBe(false);
  });
});
