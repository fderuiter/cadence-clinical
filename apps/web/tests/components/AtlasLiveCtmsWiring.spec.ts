import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { flushPromises, mount } from "@vue/test-utils";
import CtmsGreenlightSection from "../../src/components/clinical/CtmsGreenlightSection.vue";
import CtmsDelegationSection from "../../src/components/clinical/CtmsDelegationSection.vue";
import CtmsMonitoringSection from "../../src/components/clinical/CtmsMonitoringSection.vue";
import SiteActivationPanel from "../../src/components/clinical/SiteActivationPanel.vue";
import { ctmsApi } from "../../src/api/ctmsApi";
import { kernelStudiesApi } from "../../src/api/kernel/studies";
import * as sigVerification from "../../src/api/signatureVerification";
import {
  ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasDoaSignatureAction,
  buildAtlasGreenlightCertifySignatureAction,
  buildAtlasMonitoringReportSignatureAction,
  clearAtlasQueryCache,
} from "../../src/composables/useAtlasQueries";
import {
  mapAtlasReceiptsToDoaRows,
  resolveDelegationStatus,
} from "../../src/composables/atlas/useLiveDelegationController";
import { normalizeAtlasMonitoringStatus } from "../../src/composables/atlas/useLiveMonitoringController";
import { useAuthStore } from "../../src/stores/auth";

const TENANT_ID = "11111111-1111-4111-8111-111111111111";
const STUDY_ID = "22222222-2222-4222-8222-222222222222";
const SITE_ID = "33333333-3333-4333-8333-333333333333";
const SYNTHETIC_SIGNER_CREDENTIAL = "test-only-credential";

describe("Atlas Live CTMS Views Wiring (Greenlight, Activation, DoA, Monitoring)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = [
      "sysadmin",
      "sponsor_dm",
      "site_pi",
      "cra_monitor",
      "study_coordinator",
    ];
    authStore.user = {
      id: "user-1",
      username: "dr_investigator",
      email: "pi@cadence.test",
      firstName: "Jane",
      lastName: "Investigator",
      tenantId: TENANT_ID,
    };
  });

  afterEach(() => {
    clearAtlasQueryCache();
    vi.restoreAllMocks();
  });

  it("certifies live Atlas greenlight via ClinicalSignatureModal and invalidates SiteActivationPanel compliance", async () => {
    vi.spyOn(atlasApi, "getSiteGreenlight").mockResolvedValue({
      greenlight_record_id: "gl-1",
      tenant_key: TENANT_ID,
      study_key: STUDY_ID,
      site_key: SITE_ID,
      country_code: "US",
      completed_facet_count: 6,
      is_greenlit: false,
      status: "READY",
      audit_block_hash: "hash-1",
      evaluated_at_utc: "2026-12-01T10:00:00Z",
      study_code: "CAD-101",
      site_code: "SITE-101",
      is_overridden: false,
      unfulfilled_facets: [],
      readiness_revision: "v1-rev-ready",
    } as never);
    const stepUpSpy = vi
      .spyOn(sigVerification, "requestStepUpSignature")
      .mockResolvedValue({
        sig_token: "sig-greenlight-999",
        expires_in_seconds: 300,
      } as never);
    const certifySpy = vi
      .spyOn(atlasApi, "certifySiteGreenlight")
      .mockResolvedValue({
        greenlight_record_id: "gl-1",
        tenant_key: TENANT_ID,
        study_key: STUDY_ID,
        site_key: SITE_ID,
        country_code: "US",
        completed_facet_count: 6,
        is_greenlit: true,
        status: "CERTIFIED",
        audit_block_hash: "hash-2",
        evaluated_at_utc: "2026-12-01T11:00:00Z",
        certified_by: "dr_investigator",
        certified_at_utc: "2026-12-01T11:00:00Z",
        study_code: "CAD-101",
        site_code: "SITE-101",
        is_overridden: false,
        unfulfilled_facets: [],
        readiness_revision: "v2-rev-certified",
      } as never);
    const complianceSpy = vi
      .spyOn(atlasApi, "getSiteComplianceStatus")
      .mockResolvedValue({
        study_id: STUDY_ID,
        site_id: SITE_ID,
        is_complete: true,
        is_activated: false,
        missing_documents: [],
      } as never);

    const activationWrapper = mount(SiteActivationPanel, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    const greenlightWrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    expect(complianceSpy).toHaveBeenCalledTimes(1);

    await greenlightWrapper
      .find("#greenlight-certify-reason")
      .setValue("All 6 startup facets verified");
    await greenlightWrapper
      .find("#btn-certify-site-greenlight")
      .trigger("click");
    await flushPromises();

    const sigModal = greenlightWrapper.findComponent({
      name: "ClinicalSignatureModal",
    });
    expect(sigModal.props("isOpen")).toBe(true);

    sigModal.vm.$emit("submit", {
      username: "dr_investigator",
      password: SYNTHETIC_SIGNER_CREDENTIAL,
      totp: null,
      signerName: "Jane Investigator",
      signerRole: "Sponsor Admin",
      meaningCode: "APPROVAL",
      meaningLabel: "Certify Site Greenlight (Atlas)",
    });
    await flushPromises();

    expect(stepUpSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        action: buildAtlasGreenlightCertifySignatureAction(
          STUDY_ID,
          SITE_ID,
          "v1-rev-ready"
        ),
        semanticAction: ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
      })
    );
    expect(certifySpy).toHaveBeenCalledWith(
      expect.objectContaining({
        studyKey: STUDY_ID,
        siteKey: SITE_ID,
        expectedReadinessRevision: "v1-rev-ready",
        sigToken: "sig-greenlight-999",
      })
    );
    expect(complianceSpy.mock.calls.length).toBeGreaterThanOrEqual(2);
    activationWrapper.unmount();
    greenlightWrapper.unmount();
  });

  it("refuses to sign a greenlight certification when the readiness facets changed after the page loaded", async () => {
    const readyStatus = {
      greenlight_record_id: "gl-1",
      tenant_key: TENANT_ID,
      study_key: STUDY_ID,
      site_key: SITE_ID,
      country_code: "US",
      completed_facet_count: 6,
      is_greenlit: false,
      status: "Ready",
      audit_block_hash: "hash-1",
      evaluated_at_utc: "2026-12-01T10:00:00Z",
      study_code: "CAD-101",
      site_code: "SITE-101",
      is_overridden: false,
      unfulfilled_facets: [],
      readiness_revision: "v1-rev-ready",
    };
    const getSpy = vi
      .spyOn(atlasApi, "getSiteGreenlight")
      .mockResolvedValueOnce(readyStatus as never)
      .mockResolvedValue({
        ...readyStatus,
        completed_facet_count: 5,
        status: "Pending",
        audit_block_hash: "hash-2",
        evaluated_at_utc: "2026-12-01T10:30:00Z",
        unfulfilled_facets: [
          "RegulatoryApproved: IRB/IEC and regulatory approval is pending.",
        ],
        readiness_revision: "v2-rev-pending",
      } as never);
    const stepUpSpy = vi.spyOn(sigVerification, "requestStepUpSignature");
    const certifySpy = vi.spyOn(atlasApi, "certifySiteGreenlight");

    const wrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    await wrapper
      .find("#greenlight-certify-reason")
      .setValue("All 6 startup facets verified");
    await wrapper.find("#btn-certify-site-greenlight").trigger("click");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "ClinicalSignatureModal" });
    sigModal.vm.$emit("submit", {
      username: "dr_investigator",
      password: SYNTHETIC_SIGNER_CREDENTIAL,
      totp: null,
      signerName: "Jane Investigator",
      signerRole: "Sponsor Admin",
      meaningCode: "APPROVAL",
      meaningLabel: "Certify Site Greenlight (Atlas)",
    });
    await flushPromises();

    expect(getSpy).toHaveBeenCalledTimes(2);
    expect(stepUpSpy).not.toHaveBeenCalled();
    expect(certifySpy).not.toHaveBeenCalled();
    expect(String(sigModal.props("error"))).toContain(
      "changed since you opened it"
    );
    expect(sigModal.text()).toContain("changed since you opened it");
    wrapper.unmount();
  });

  it("refreshes readiness and refuses to retry the old signature when certification returns 412 stale revision", async () => {
    const readyStatus = {
      greenlight_record_id: "gl-1",
      tenant_key: TENANT_ID,
      study_key: STUDY_ID,
      site_key: SITE_ID,
      country_code: "US",
      completed_facet_count: 6,
      is_greenlit: false,
      status: "Ready",
      audit_block_hash: "hash-1",
      evaluated_at_utc: "2026-12-01T10:00:00Z",
      study_code: "CAD-101",
      site_code: "SITE-101",
      is_overridden: false,
      unfulfilled_facets: [],
      readiness_revision: "v1-rev-ready",
    };
    const getSpy = vi
      .spyOn(atlasApi, "getSiteGreenlight")
      .mockResolvedValueOnce(readyStatus as never)
      .mockResolvedValueOnce(readyStatus as never)
      .mockResolvedValue({
        ...readyStatus,
        completed_facet_count: 5,
        status: "Pending",
        unfulfilled_facets: ["StaffDelegated: Active DoA is missing."],
        readiness_revision: "v2-rev-doa-revoked",
      } as never);
    const stepUpSpy = vi
      .spyOn(sigVerification, "requestStepUpSignature")
      .mockResolvedValue({
        sig_token: "sig-greenlight-stale",
        expires_in_seconds: 300,
      } as never);
    const certifySpy = vi
      .spyOn(atlasApi, "certifySiteGreenlight")
      .mockRejectedValue(
        Object.assign(new Error("Precondition Failed"), {
          status: 412,
          code: "CONCURRENCY_CONFLICT",
        })
      );

    const wrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    await wrapper
      .find("#greenlight-certify-reason")
      .setValue("Certify before concurrent DoA revocation");
    await wrapper.find("#btn-certify-site-greenlight").trigger("click");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "ClinicalSignatureModal" });
    sigModal.vm.$emit("submit", {
      username: "dr_investigator",
      password: SYNTHETIC_SIGNER_CREDENTIAL,
      totp: null,
      signerName: "Jane Investigator",
      signerRole: "Sponsor Admin",
      meaningCode: "APPROVAL",
      meaningLabel: "Certify Site Greenlight (Atlas)",
    });
    await flushPromises();

    expect(stepUpSpy).toHaveBeenCalledTimes(1);
    expect(certifySpy).toHaveBeenCalledTimes(1);
    expect(getSpy).toHaveBeenCalledTimes(3);
    expect(String(sigModal.props("error"))).toContain(
      "Review the updated readiness state and sign again"
    );
    wrapper.unmount();
  });

  it("does not write a greenlight evaluation when a site with no record is only opened", async () => {
    vi.spyOn(atlasApi, "getSiteGreenlight").mockRejectedValue(
      Object.assign(new Error("Not Found"), { status: 404 })
    );
    const evaluateSpy = vi
      .spyOn(atlasApi, "evaluateSiteGreenlight")
      .mockResolvedValue({
        greenlight_record_id: "gl-new",
        tenant_key: TENANT_ID,
        study_key: STUDY_ID,
        site_key: SITE_ID,
        country_code: "US",
        completed_facet_count: 0,
        is_greenlit: false,
        status: "Pending",
        audit_block_hash: "hash-new",
        evaluated_at_utc: "2026-12-01T10:00:00Z",
        study_code: "CAD-101",
        site_code: "SITE-101",
        is_overridden: false,
        unfulfilled_facets: [
          "RegulatoryApproved: IRB/IEC and regulatory approval is pending.",
        ],
      } as never);

    const wrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    expect(evaluateSpy).not.toHaveBeenCalled();
    expect(wrapper.find("#greenlight-not-evaluated-note").exists()).toBe(true);

    await wrapper.find("#greenlight-scope-form").trigger("submit");
    await flushPromises();

    expect(evaluateSpy).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it("grants live Atlas DoA with record-bound step-up signature action", async () => {
    vi.spyOn(atlasApi, "listDelegations").mockResolvedValue([]);
    const stepUpSpy = vi
      .spyOn(sigVerification, "requestStepUpSignature")
      .mockResolvedValue({
        sig_token: "sig-doa-777",
        expires_in_seconds: 300,
      } as never);
    const grantSpy = vi.spyOn(atlasApi, "grantDelegation").mockResolvedValue({
      assignment_record_id: "doa-1",
      assignee_actor_id: "crc_alice",
      capability: "CRF_DATA_ENTRY",
      scope_key: null,
      status: "ACTIVE",
      effective_immediately: true,
      propagation_latency_ms: 12,
      signature_receipt_id: "rec-1",
      audit_block_hash: "h-1",
      recorded_at_utc: "2026-12-01T12:00:00Z",
    } as never);

    const wrapper = mount(CtmsDelegationSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    await wrapper.find("#del-staff-user").setValue("crc_alice");
    await wrapper.find("#del-start-date").setValue("2026-12-01");
    await wrapper
      .find("#del-change-reason")
      .setValue("Delegate eCRF entry authority");
    await wrapper.find("form.mutation-card").trigger("submit");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "ClinicalSignatureModal" });
    expect(sigModal.props("isOpen")).toBe(true);
    sigModal.vm.$emit("submit", {
      username: "dr_investigator",
      password: SYNTHETIC_SIGNER_CREDENTIAL,
      totp: null,
      signerName: "Jane Investigator",
      signerRole: "Site PI",
      meaningCode: "APPROVAL",
      meaningLabel: "PI Delegation of Authority",
    });
    await flushPromises();

    expect(stepUpSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        action: buildAtlasDoaSignatureAction(
          "grant",
          STUDY_ID,
          SITE_ID,
          "crc_alice",
          "CRF_DATA_ENTRY",
          null
        ),
      })
    );
    expect(grantSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        studyKey: STUDY_ID,
        siteKey: SITE_ID,
        assigneeActorId: "crc_alice",
        sigToken: "sig-doa-777",
      })
    );
    wrapper.unmount();
  });

  it("loads and schedules live Atlas monitoring visits", async () => {
    const listSpy = vi
      .spyOn(atlasApi, "listMonitoringVisits")
      .mockResolvedValue([
        {
          visit_id: "vis-1",
          study_key: STUDY_ID,
          site_key: SITE_ID,
          visit_type: "IMV",
          monitor_actor_id: "cra_01",
          scheduled_date_utc: "2026-12-15T09:00:00Z",
          completed_at_utc: null,
          status: "SCHEDULED",
          findings: [],
        },
      ] as never);
    const scheduleSpy = vi
      .spyOn(atlasApi, "scheduleMonitoringVisit")
      .mockResolvedValue({
        visit_id: "vis-2",
        study_key: STUDY_ID,
        site_key: SITE_ID,
        visit_type: "IMV",
        monitor_actor_id: "cra_01",
        scheduled_date_utc: "2026-12-20T09:00:00Z",
        completed_at_utc: null,
        status: "SCHEDULED",
        findings: [],
      } as never);

    const wrapper = mount(CtmsMonitoringSection, {
      props: { studyCode: STUDY_ID, siteId: SITE_ID },
    });
    await flushPromises();

    expect(listSpy).toHaveBeenCalledWith(STUDY_ID, SITE_ID);
    expect(wrapper.text()).toContain("cra_01");

    await wrapper.find("#new-visit-site").setValue(SITE_ID);
    await wrapper.find("#new-visit-cra").setValue("cra_01");
    await wrapper.find("#new-visit-date").setValue("2026-12-20");
    await wrapper
      .find("#new-visit-reason")
      .setValue("Quarterly interim review");
    await wrapper.find("#schedule-visit-form").trigger("submit");
    await flushPromises();

    expect(scheduleSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        studyKey: STUDY_ID,
        siteKey: SITE_ID,
        reasonForChange: "Quarterly interim review",
      })
    );
    wrapper.unmount();
  });

  it("normalizes PascalCase Atlas monitoring statuses (Scheduled/Reported), selects letter templates, and enforces Part 11 e-signature on report filing", async () => {
    expect(normalizeAtlasMonitoringStatus("Scheduled")).toBe("SCHEDULED");
    expect(normalizeAtlasMonitoringStatus("Reported")).toBe("COMPLETED");
    expect(normalizeAtlasMonitoringStatus("completed")).toBe("COMPLETED");

    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      { ref: `Study:${STUDY_ID}@1`, code: "CAD-101", title: "CAD-101" },
    ] as never);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([
      { ref: `Site:${SITE_ID}@1`, code: "SITE-101", name: "Boston Site" },
    ] as never);
    const ctmsListSpy = vi.spyOn(ctmsApi, "listMonitoringVisits");
    const ctmsCompleteSpy = vi.spyOn(ctmsApi, "completeMonitoringVisit");
    const listSpy = vi
      .spyOn(atlasApi, "listMonitoringVisits")
      .mockResolvedValue([
        {
          visit_id: "vis-sched-1",
          study_key: STUDY_ID,
          site_key: SITE_ID,
          visit_type: "IMV",
          monitor_actor_id: "cra_01",
          scheduled_date_utc: "2026-12-15T09:00:00Z",
          completed_at_utc: null,
          status: "Scheduled",
          findings: [],
        },
        {
          visit_id: "vis-rep-2",
          study_key: STUDY_ID,
          site_key: SITE_ID,
          visit_type: "SIV",
          monitor_actor_id: "cra_01",
          scheduled_date_utc: "2026-12-10T09:00:00Z",
          completed_at_utc: "2026-12-11T14:00:00Z",
          status: "Reported",
          findings: ["MINOR: Consent log verified"],
        },
      ] as never);
    const stepUpSpy = vi
      .spyOn(sigVerification, "requestStepUpSignature")
      .mockResolvedValue({
        sig_token: "sig-monitoring-report-555",
        expires_in_seconds: 300,
      } as never);
    const fileReportSpy = vi
      .spyOn(atlasApi, "fileMonitoringReport")
      .mockResolvedValue({
        visit_id: "vis-sched-1",
        study_key: STUDY_ID,
        site_key: SITE_ID,
        visit_type: "IMV",
        monitor_actor_id: "cra_01",
        scheduled_date_utc: "2026-12-15T09:00:00Z",
        completed_at_utc: "2026-12-15T16:00:00Z",
        status: "Reported",
        findings: ["MINOR: Source data verified"],
        reported_by: "dr_investigator",
        signature_receipt_id: "sig-rcpt-555",
      } as never);

    const wrapper = mount(CtmsMonitoringSection, {
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();

    expect(listSpy).toHaveBeenCalledWith(STUDY_ID, SITE_ID);
    expect(ctmsListSpy).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("SITE-101");
    expect(wrapper.text()).not.toContain(STUDY_ID);
    expect(wrapper.text()).not.toContain(SITE_ID);

    // PascalCase "Scheduled" renders Complete; PascalCase "Reported" renders Sign off
    expect(
      wrapper.find('[data-testid="btn-complete-visit-vis-sched-1"]').exists()
    ).toBe(true);
    expect(
      wrapper.find('[data-testid="btn-signoff-visit-vis-rep-2"]').exists()
    ).toBe(true);

    // Letter template selection: Scheduled -> confirmation_letter, Reported -> follow_up_letter
    await wrapper
      .find('[data-testid="btn-compile-letter-vis-sched-1"]')
      .trigger("click");
    expect(
      (wrapper.find("#compile-letter-template").element as HTMLSelectElement)
        .value
    ).toBe("confirmation_letter");
    await wrapper
      .find('[data-testid="btn-compile-letter-vis-rep-2"]')
      .trigger("click");
    expect(
      (wrapper.find("#compile-letter-template").element as HTMLSelectElement)
        .value
    ).toBe("follow_up_letter");

    // Filing a report on a Scheduled visit opens ClinicalSignatureModal and sends X-Sig-Token
    await wrapper
      .find('[data-testid="btn-complete-visit-vis-sched-1"]')
      .trigger("click");
    await wrapper
      .find("#complete-finding-desc")
      .setValue("Source data verified");
    await wrapper
      .find("#complete-visit-reason")
      .setValue("Filing interim monitoring report");
    await wrapper.find("#btn-confirm-complete-visit").trigger("click");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "ClinicalSignatureModal" });
    expect(sigModal.props("isOpen")).toBe(true);
    sigModal.vm.$emit("submit", {
      username: "dr_investigator",
      password: SYNTHETIC_SIGNER_CREDENTIAL,
      totp: null,
      signerName: "Jane Investigator",
      signerRole: "CRA Monitor",
      meaningCode: "APPROVAL",
      meaningLabel: "Monitoring Visit Report Filing",
    });
    await flushPromises();

    expect(stepUpSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        action: buildAtlasMonitoringReportSignatureAction("vis-sched-1"),
        semanticAction: ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
      })
    );
    expect(fileReportSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        visitId: "vis-sched-1",
        studyKey: STUDY_ID,
        findings: ["MINOR: Source data verified"],
        reasonForChange: "Filing interim monitoring report",
        sigToken: "sig-monitoring-report-555",
      })
    );
    expect(ctmsCompleteSpy).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("maps PascalCase Revoked Atlas DoA receipts to REVOKED and resolves human-readable codes without ctmsApi fallback", async () => {
    const rows = mapAtlasReceiptsToDoaRows("SITE-101", [
      {
        assignment_record_id: "doa-rev-1",
        assignee_actor_id: "crc_bob",
        capability: "CRF_DATA_ENTRY",
        scope_key: null,
        status: "Revoked",
        effective_immediately: true,
        propagation_latency_ms: 8,
        signature_receipt_id: "rcpt-rev-1",
        audit_block_hash: "h-rev-1",
        recorded_at_utc: "2026-12-05T10:00:00Z",
      } as never,
    ]);
    expect(rows[0].is_active).toBe(false);
    expect(resolveDelegationStatus(rows[0])).toBe("REVOKED");

    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      { ref: `Study:${STUDY_ID}@1`, code: "CAD-101", title: "CAD-101" },
    ] as never);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([
      { ref: `Site:${SITE_ID}@1`, code: "SITE-101", name: "Boston Site" },
    ] as never);
    const ctmsDoaSpy = vi.spyOn(ctmsApi, "getSiteDoaLog");
    const atlasDoaSpy = vi
      .spyOn(atlasApi, "listDelegations")
      .mockResolvedValue([
        {
          assignment_record_id: "doa-rev-1",
          assignee_actor_id: "crc_bob",
          capability: "CRF_DATA_ENTRY",
          scope_key: null,
          status: "Revoked",
          effective_immediately: true,
          propagation_latency_ms: 8,
          signature_receipt_id: "rcpt-rev-1",
          audit_block_hash: "h-rev-1",
          recorded_at_utc: "2026-12-05T10:00:00Z",
        },
      ] as never);

    const wrapper = mount(CtmsDelegationSection, {
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();

    expect(atlasDoaSpy).toHaveBeenCalledWith(STUDY_ID, SITE_ID);
    expect(ctmsDoaSpy).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Revoked");
    expect(wrapper.find("#btn-doa-revoke-doa-rev-1").exists()).toBe(false);
    expect(wrapper.text()).not.toContain(STUDY_ID);
    expect(wrapper.text()).not.toContain(SITE_ID);
    wrapper.unmount();
  });

  it("resolves human-readable codes for live greenlight and surfaces guidance instead of calling ctmsApi when unresolvable", async () => {
    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      { ref: `Study:${STUDY_ID}@1`, code: "CAD-101", title: "CAD-101" },
    ] as never);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([
      { ref: `Site:${SITE_ID}@1`, code: "SITE-101", name: "Boston Site" },
    ] as never);
    const ctmsMatrixSpy = vi.spyOn(ctmsApi, "getCountryGreenlightMatrix");
    const atlasGreenlightSpy = vi
      .spyOn(atlasApi, "getSiteGreenlight")
      .mockResolvedValue({
        greenlight_record_id: "gl-101",
        tenant_key: TENANT_ID,
        study_key: STUDY_ID,
        site_key: SITE_ID,
        country_code: "US",
        completed_facet_count: 6,
        is_greenlit: false,
        status: "Ready",
        audit_block_hash: "h-1",
        evaluated_at_utc: "2026-12-01T10:00:00Z",
        study_code: "CAD-101",
        site_code: "SITE-101",
        is_overridden: false,
        unfulfilled_facets: [],
        readiness_revision: "v1-rev",
      } as never);

    const wrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();

    expect(atlasGreenlightSpy).toHaveBeenCalledWith(STUDY_ID, SITE_ID);
    expect(ctmsMatrixSpy).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Site SITE-101");
    expect(wrapper.text()).not.toContain(STUDY_ID);
    expect(wrapper.text()).not.toContain(SITE_ID);
    wrapper.unmount();

    // Unresolvable code surfaces guidance and never falls back to deprecated ctmsApi
    const badWrapper = mount(CtmsGreenlightSection, {
      props: { studyCode: "UNKNOWN-STUDY", siteId: "SITE-101" },
    });
    await flushPromises();

    expect(ctmsMatrixSpy).not.toHaveBeenCalled();
    expect(badWrapper.text()).toContain("UNKNOWN-STUDY");
    badWrapper.unmount();
  });
});
