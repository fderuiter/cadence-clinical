import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import axe from "axe-core";
import { executionApi } from "../src/api/executionApi";
import { kernelApi } from "../src/api/kernelApi";
import { kernelGovernanceApi } from "../src/api/kernelGovernanceApi";
import AddParticipantForm from "../src/components/canvas/AddParticipantForm.vue";
import LocksSection from "../src/components/canvas/LocksSection.vue";
import SiteActivationPanel from "../src/components/clinical/SiteActivationPanel.vue";
import { useAuthStore } from "../src/stores/auth";
import { useStudyCanvasStore } from "../src/stores/studyCanvas";

vi.mock("../src/api/executionApi", () => ({
  executionApi: {
    getSiteComplianceStatus: vi.fn(),
    activateSite: vi.fn(),
    attestSiteReadiness: vi.fn(),
    addSubject: vi.fn(),
    listSubjects: vi.fn().mockResolvedValue({
      items: [],
      total: 0,
      limit: 50,
      offset: 0,
    }),
  },
}));

vi.mock("../src/api/kernelApi", () => ({
  kernelApi: {
    search: vi.fn().mockResolvedValue([]),
    getChildren: vi.fn().mockResolvedValue([]),
    canI: vi.fn(),
    createSite: vi.fn(),
    linkSiteToStudy: vi.fn(),
    listStudies: vi.fn().mockResolvedValue([]),
    listStudyLocks: vi.fn(),
    getStudyLockReadiness: vi.fn(),
  },
  describeKernelError: (err: unknown) =>
    err instanceof Error ? err.message : String(err),
}));

vi.mock("../src/api/kernelGovernanceApi", () => ({
  kernelGovernanceApi: {
    listStudySites: vi.fn().mockResolvedValue([]),
    linkStudySite: vi.fn(),
    activateStudySite: vi.fn(),
  },
}));

vi.mock("../src/api/ctmsApi", () => ({
  ctmsApi: {
    listSiteMilestones: vi.fn().mockResolvedValue([]),
  },
}));

const REQUIRED_ARTIFACTS = [
  "IRB_IEC_APPROVAL",
  "INVESTIGATOR_PROTOCOL_SIGNATURE",
  "DELEGATION_QUALIFICATION_LOG",
  "SITE_INITIATION_READINESS",
];

describe("Capture self-attested site readiness, token scope refresh, and founder lock.apply", () => {
  let pinia: ReturnType<typeof createPinia>;
  let router: ReturnType<typeof createRouter>;

  beforeEach(async () => {
    pinia = createPinia();
    setActivePinia(pinia);
    router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
        { path: "/plans", name: "plans", component: { template: "<div />" } },
      ],
    });
    await router.push("/studies/CAD-101?stage=start&section=site-activation");
    await router.isReady();

    vi.clearAllMocks();
    vi.mocked(kernelApi.search).mockResolvedValue([]);
    vi.mocked(kernelApi.getChildren).mockResolvedValue([]);
    vi.mocked(kernelGovernanceApi.listStudySites).mockResolvedValue([]);
    vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders the two-column external regulatory readiness checklist in Capture workspaces, validates all 4 items + reason, and activates the site with zero axe violations", async () => {
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.rawRoles = ["Sponsor Admin"];
    auth.applyEntitlements({
      tenant_ref: "tenant:01960000-0000-7000-8000-000000000001",
      tenant_id: "01960000-0000-7000-8000-000000000001",
      subscription_ref: "subscription:01960000-0000-7000-8000-000000000002",
      tier: "Individual",
      status: "Trialing",
      started_at: "2026-11-01T00:00:00Z",
      trial_ends_at: "2026-12-01T00:00:00Z",
      is_read_only: false,
      product_families: ["Blueprint", "Capture"],
      baseline_capabilities: ["audit_trail", "electronic_signatures"],
      environment_notice: "",
    });

    vi.mocked(executionApi.getSiteComplianceStatus)
      .mockResolvedValueOnce({
        study_id: "CAD-101",
        site_id: "SITE-102",
        milestone: "SITE_ACTIVATION",
        is_complete: false,
        missing_documents: [],
        is_activated: false,
        activated_at: null,
        activated_by: null,
      })
      .mockResolvedValueOnce({
        study_id: "CAD-101",
        site_id: "SITE-102",
        milestone: "SITE_ACTIVATION",
        is_complete: true,
        missing_documents: [],
        is_activated: true,
        activated_at: "2026-11-20T12:30:00Z",
        activated_by: "founder-01",
      });
    vi.mocked(executionApi.attestSiteReadiness).mockResolvedValueOnce({
      status: "success",
      message: "Site SITE-102 readiness attested and activated successfully.",
    });

    const wrapper = mount(SiteActivationPanel, {
      props: { studyCode: "CAD-101", siteId: "SITE-102" },
      global: { plugins: [pinia, router] },
      attachTo: document.body,
    });
    await flushPromises();

    expect(wrapper.find("#site-readiness-checklist").exists()).toBe(true);
    const attestBtn = wrapper.find("#btn-attest-site-readiness");
    expect(attestBtn.exists()).toBe(true);
    expect(attestBtn.text()).toBe("Attest readiness & activate SITE-102");
    expect((attestBtn.element as HTMLButtonElement).disabled).toBe(true);
    expect(wrapper.find("#btn-activate-site").exists()).toBe(false);

    const axeResults = await axe.run(wrapper.element, {
      rules: { region: { enabled: false } },
    });
    expect(axeResults.violations).toEqual([]);

    // Check only 3 of 4 items -> still disabled
    for (const code of REQUIRED_ARTIFACTS.slice(0, 3)) {
      await wrapper.find(`#readiness-item-${code}`).setValue(true);
    }
    await wrapper
      .find("#site-activation-reason")
      .setValue("Verified external ISF approvals for SITE-102");
    expect((attestBtn.element as HTMLButtonElement).disabled).toBe(true);

    // Check 4th item -> enabled
    await wrapper
      .find(`#readiness-item-${REQUIRED_ARTIFACTS[3]}`)
      .setValue(true);
    expect((attestBtn.element as HTMLButtonElement).disabled).toBe(false);

    await attestBtn.trigger("click");
    await flushPromises();

    expect(executionApi.attestSiteReadiness).toHaveBeenCalledWith(
      "SITE-102",
      "CAD-101",
      REQUIRED_ARTIFACTS,
      "Verified external ISF approvals for SITE-102"
    );
    expect(wrapper.find("#site-activated-summary").exists()).toBe(true);
    expect(wrapper.find("#site-readiness-checklist").exists()).toBe(false);
    wrapper.unmount();
  });

  it("shows only eTMF status and hides the self-attestation checklist when the workspace holds Orbit", async () => {
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.rawRoles = ["Data Manager"];
    auth.applyEntitlements({
      tenant_ref: "tenant:01960000-0000-7000-8000-000000000001",
      tenant_id: "01960000-0000-7000-8000-000000000001",
      subscription_ref: "subscription:01960000-0000-7000-8000-000000000002",
      tier: "Complete",
      status: "Active",
      started_at: "2026-11-01T00:00:00Z",
      trial_ends_at: null,
      is_read_only: false,
      product_families: ["Blueprint", "Capture", "Orbit"],
      baseline_capabilities: ["audit_trail", "electronic_signatures"],
      environment_notice: "",
    });

    vi.mocked(executionApi.getSiteComplianceStatus).mockResolvedValueOnce({
      study_id: "CAD-101",
      site_id: "SITE-102",
      milestone: "SITE_ACTIVATION",
      is_complete: false,
      missing_documents: ["FDA Form 1572"],
      is_activated: false,
      activated_at: null,
      activated_by: null,
    });

    const wrapper = mount(SiteActivationPanel, {
      props: { studyCode: "CAD-101", siteId: "SITE-102" },
      global: { plugins: [pinia, router] },
    });
    await flushPromises();

    expect(wrapper.find("#site-readiness-checklist").exists()).toBe(false);
    expect(wrapper.find("#btn-attest-site-readiness").exists()).toBe(false);
    expect(wrapper.find("#site-missing-documents").text()).toContain(
      "FDA Form 1572"
    );
    expect(wrapper.find("#btn-activate-site").exists()).toBe(true);
    expect(
      (wrapper.find("#btn-activate-site").element as HTMLButtonElement).disabled
    ).toBe(true);
  });

  it("awaits syncCallerSiteScope (authStore.refresh(-1)) after quick-creating or kernel-linking a site in SiteActivationPanel and AddParticipantForm", async () => {
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.rawRoles = ["Sponsor Admin", "Sponsor Designer", "Trial Coordinator"];
    auth.siteIds = ["SITE-DEFAULT"];
    auth.assignedSites = ["SITE-DEFAULT"];
    const refreshSpy = vi.spyOn(auth, "refresh").mockResolvedValue(true);

    vi.mocked(kernelApi.createSite).mockResolvedValue({
      ref: "site:01960000-0000-7000-8000-000000000055",
      code: "SITE-NEW",
      name: "Pacific Clinical Site",
      country: "US",
    } as never);
    vi.mocked(kernelApi.linkSiteToStudy).mockResolvedValue({
      study_site_ref: "study_site:01960000-0000-7000-8000-000000000056",
    } as never);
    vi.mocked(kernelApi.search).mockResolvedValue([
      {
        ref: "study:01960000-0000-7000-8000-000000000010",
        kind: "study",
        code: "CAD-101",
        title: "Cadence 101",
        exact_code: true,
      } as never,
    ]);
    vi.mocked(kernelGovernanceApi.linkStudySite).mockResolvedValue({
      study_site_ref: "study_site:01960000-0000-7000-8000-000000000057",
      site_code: "SITE-LINKED",
      status: "Selected",
      effective_versions: [],
    } as never);

    // 1. SiteActivationPanel quick-site registration + kernel link
    const panel = mount(SiteActivationPanel, {
      props: { studyCode: "CAD-101" },
      global: { plugins: [pinia, router] },
    });
    await flushPromises();

    await panel.find("#btn-site-activation-new-site").trigger("click");
    await panel.find("#site-activation-new-code").setValue("SITE-NEW");
    await panel.find("#site-activation-new-country").setValue("US");
    await panel
      .find("#site-activation-new-name")
      .setValue("Pacific Clinical Site");
    await panel
      .find("#site-activation-new-institution")
      .setValue("Pacific Medical Center");
    await panel
      .find("#site-activation-new-reason")
      .setValue("Register new site");
    await panel.find("#site-activation-create-site-form").trigger("submit");
    await flushPromises();

    expect(refreshSpy).toHaveBeenCalledWith(-1);
    expect(auth.siteIds).toContain("SITE-NEW");
    expect(auth.assignedSites).toContain("SITE-NEW");

    // 2. SiteActivationPanel linkSiteInKernel
    refreshSpy.mockClear();
    await panel.find("#site-activation-site").setValue("SITE-LINKED");
    await flushPromises();
    await panel
      .find("#kernel-site-link-reason")
      .setValue("Link existing site to study");
    await panel.find("#btn-link-kernel-site").trigger("click");
    await flushPromises();

    expect(refreshSpy).toHaveBeenCalledWith(-1);
    expect(auth.siteIds).toContain("SITE-LINKED");

    // 3. AddParticipantForm inline site creation
    refreshSpy.mockClear();
    vi.mocked(kernelApi.createSite).mockResolvedValueOnce({
      ref: "site:01960000-0000-7000-8000-000000000058",
      code: "SITE-INLINE",
      name: "Inline Site",
      country: "US",
    } as never);
    const canvas = useStudyCanvasStore();
    canvas.studyCode = "CAD-101";

    const addForm = mount(AddParticipantForm, {
      props: { defaultSiteId: "" },
      global: { plugins: [pinia, router] },
    });
    await flushPromises();

    await addForm.find("#btn-add-participant-new-site").trigger("click");
    await addForm.find("#inline-site-code").setValue("SITE-INLINE");
    await addForm.find("#inline-site-name").setValue("Inline Site");
    await addForm.find("#inline-site-country").setValue("US");
    await addForm.find("#inline-site-institution").setValue("Inline Hospital");
    await addForm
      .find("#inline-site-reason")
      .setValue("Inline site registration");
    await addForm.find("#btn-confirm-inline-site").trigger("click");
    await flushPromises();

    expect(refreshSpy).toHaveBeenCalledWith(-1);
    expect(auth.siteIds).toContain("SITE-INLINE");
  });

  it("enables #btn-apply-study-lock in LocksSection when a trial founder holds lock.apply from TRIAL_DATA_MANAGER", async () => {
    const STUDY_REF = "study:01960000-0000-7000-8000-000000000010";
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.rawRoles = ["Sponsor Admin", "Sponsor Designer", "Trial Coordinator"];

    vi.mocked(kernelApi.search).mockResolvedValue([
      {
        ref: STUDY_REF,
        kind: "study",
        code: "CAD-101",
        title: "Cadence 101",
        exact_code: true,
      } as never,
    ]);
    vi.mocked(kernelApi.listStudyLocks).mockResolvedValue({
      study_ref: STUDY_REF,
      study_code: "CAD-101",
      valid_at: "2026-11-20T10:00:00Z",
      known_at: "2026-11-20T10:00:00Z",
      locks: [],
      hidden: { more_exist: false, reasons: [] },
    } as never);
    vi.mocked(kernelApi.getStudyLockReadiness).mockResolvedValue({
      study_ref: STUDY_REF,
      scope_ref: STUDY_REF,
      scope_kind: "study",
      ready_for_lock: true,
      open_query_count: 0,
      missing_required_item_count: 0,
      blockers: [],
      valid_at: "2026-11-20T10:00:00Z",
      known_at: "2026-11-20T10:00:00Z",
    } as never);
    vi.mocked(kernelApi.canI).mockResolvedValue({
      capability: "lock.apply",
      verb_class: "Approve",
      resource: STUDY_REF,
      permitted: true,
      reason: null,
      explanation: {
        subject: STUDY_REF,
        claim: "Permitted via TRIAL_DATA_MANAGER grant",
        producer: "kernel.authorization",
        steps: [],
        conditions: [],
        next_actions: [],
      },
    } as never);

    const wrapper = mount(LocksSection, {
      props: { studyCode: "CAD-101" },
      global: { plugins: [pinia, router] },
    });
    await flushPromises();

    expect(wrapper.find("#study-locks-readonly-posture").exists()).toBe(false);
    expect(wrapper.find("#btn-apply-study-lock").exists()).toBe(true);
    expect(
      (wrapper.find("#btn-apply-study-lock").element as HTMLButtonElement)
        .disabled
    ).toBe(true);

    await wrapper
      .find("#lock-apply-reason")
      .setValue("Interim analysis cut after query closure");
    await flushPromises();

    expect(
      (wrapper.find("#btn-apply-study-lock").element as HTMLButtonElement)
        .disabled
    ).toBe(false);
  });
});
