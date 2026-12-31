import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia, type Pinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { defineComponent, h } from "vue";
import { notifySessionCacheCleared } from "../src/auth/sessionCoordinator.js";
import {
  buildScopedWorkflowLocation,
  buildScopedWorkflowPath,
  resolveWorkspaceNavigationScope,
} from "../src/canvas/palette";
import { ctmsApi } from "../src/api/ctmsApi";
import { executionApi } from "../src/api/executionApi";
import { kernelApi } from "../src/api/kernelApi";
import { kernelStudiesApi } from "../src/api/kernel/studies";
import { knowledgeService } from "../src/api/knowledge.js";
import { ticketsApi } from "../src/api/ticketsApi";
import { trainingApi } from "../src/api/training";
import {
  atlasApi,
  clearAtlasQueryCache,
} from "../src/composables/useAtlasQueries";
import AppShell from "../src/components/AppShell.vue";
import ContextualHelpDrawer from "../src/components/ContextualHelpDrawer.vue";
import SiteActivationPanel from "../src/components/clinical/SiteActivationPanel.vue";
import SsuGreenlightConsole from "../src/components/clinical/SsuGreenlightConsole.vue";
import StudySubjectsBar from "../src/components/clinical/StudySubjectsBar.vue";
import { useScopedWorkspaceSection } from "../src/composables/useScopedWorkspaceSection";
import { readRouteScopeQuery } from "../src/composables/useRouteScopeSync";
import { useAuthStore } from "../src/stores/auth.js";
import { useClinicalScopeStore } from "../src/stores/clinicalScope";
import {
  sanitizeInternalSourceRoute,
  useKnowledgeStore,
} from "../src/stores/knowledge.js";
import {
  useStudyCanvasStore,
  type CanvasParticipant,
} from "../src/stores/studyCanvas";
import {
  resolveHydratedSubjectScope,
  resolveHydratedWorkspaceScope,
  syncWorkspaceScope,
} from "../src/stores/workspaceScope";
import CtmsLiveWorkspace from "../src/views/CtmsLiveWorkspace.vue";
import CtmsView from "../src/views/CtmsView.vue";
import EcrfView from "../src/views/EcrfView.vue";
import KnowledgeView from "../src/views/KnowledgeView.vue";
import StudyCanvasView from "../src/views/StudyCanvasView.vue";
import StudyTrainingView from "../src/views/StudyTrainingView.vue";
import TicketsView from "../src/views/TicketsView.vue";

// deid-ignore: synthetic UUID test fixtures
const ENROLLMENT_101 = "11111111-1111-4111-8111-111111111101";
const PARTICIPANT_101 = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaa101";
const ENROLLMENT_102 = "04468158-eb18-47ab-93d9-683a2417b09f";
const PARTICIPANT_102 = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbb102";

const SUBJECT_101_SUMMARY: CanvasParticipant = {
  id: PARTICIPANT_101,
  subject_id: "SUBJ-101-001",
  study_id: "CADENCE-101",
  site_id: "SITE-101",
  status: "ACTIVE",
  active_protocol_version: "1.0",
  enrollment_index: 1,
  enrollment_ref: `enrollment:${ENROLLMENT_101}`,
};

const SUBJECT_102_SUMMARY: CanvasParticipant = {
  id: PARTICIPANT_102,
  subject_id: "SUBJ-102-001",
  study_id: "CADENCE-101",
  site_id: "SITE-102",
  status: "ACTIVE",
  active_protocol_version: "1.0",
  enrollment_index: 2,
  enrollment_ref: `enrollment:${ENROLLMENT_102}`,
};

describe("Hierarchical clinical scope & support context synchronization", () => {
  let pinia: Pinia;

  beforeEach(() => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    pinia = createPinia();
    setActivePinia(pinia);
    notifySessionCacheCleared();
    if (typeof sessionStorage !== "undefined") {
      sessionStorage.clear();
    }
  });

  afterEach(() => {
    clearAtlasQueryCache();
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  it("clears child scope hierarchically in workspaceScope and StudySubjectsBar on parent study or site switches (Req 1 & AC 2)", async () => {
    const scopeStore = useClinicalScopeStore();
    const canvasStore = useStudyCanvasStore();
    canvasStore.openStudy("CADENCE-101");
    canvasStore.knownParticipants[PARTICIPANT_101] = SUBJECT_101_SUMMARY;
    canvasStore.knownParticipantsByEnrollmentId[ENROLLMENT_101] =
      SUBJECT_101_SUMMARY;

    const replace = vi.fn().mockResolvedValue(undefined);
    const mockRoute = {
      path: "/ecrf",
      params: {},
      query: {
        studyId: "CADENCE-101",
        siteId: "SITE-101",
        subjectId: "SUBJ-101-001",
      },
    };

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "SUBJ-101-001",
    });
    expect(scopeStore.activeSubjectId).toBe("SUBJ-101-001");

    // Site switch clears activeSubjectId and subjectId query param
    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-102",
      router: { replace } as never,
      route: mockRoute,
      syncRouteQuery: true,
    });
    expect(scopeStore.activeSiteId).toBe("SITE-102");
    expect(scopeStore.activeSubjectId).toBe("");
    expect(replace).toHaveBeenLastCalledWith({
      query: {
        studyId: "CADENCE-101",
        siteId: "SITE-102",
      },
    });

    // Cross-route palette resolution never pairs SITE-102 with a SITE-101 participant
    const navScope = resolveWorkspaceNavigationScope(
      {
        params: { studyCode: "CADENCE-101" },
        query: {
          stage: "conduct",
          section: "participants",
          site: "SITE-102",
          node: `enrollment:${ENROLLMENT_101}`,
        },
      },
      canvasStore,
      scopeStore
    );
    expect(navScope.siteId).toBe("SITE-102");
    expect(navScope.subjectCode).toBe("");
    expect(navScope.participantRef).toBe("");
    expect(navScope.enrollmentId).toBe("");
    expect(buildScopedWorkflowLocation("/ecrf", navScope)).toBe(
      "/ecrf?studyId=CADENCE-101&siteId=SITE-102"
    );
    expect(buildScopedWorkflowPath("/tickets", navScope)).toBe(
      "/tickets?studyId=CADENCE-101&siteId=SITE-102"
    );

    // StudySubjectsBar clears activeSiteId and activeSubjectId on study switch
    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "SUBJ-101-001",
    });
    vi.spyOn(scopeStore, "loadSubjects").mockResolvedValue(true);

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/ecrf", name: "ecrf", component: { template: "<div />" } },
      ],
    });
    await localRouter.push(
      "/ecrf?studyId=CADENCE-101&siteId=SITE-101&subjectId=SUBJ-101-001"
    );
    await localRouter.isReady();

    const barWrapper = mount(StudySubjectsBar, {
      global: { plugins: [pinia, localRouter] },
    });
    await barWrapper.find("#study-subjects-code").setValue("CADENCE-202");
    await barWrapper.find("#study-subjects-bar").trigger("submit");
    await flushPromises();

    expect(scopeStore.activeStudyId).toBe("CADENCE-202");
    expect(scopeStore.activeSiteId).toBe("");
    expect(scopeStore.activeSubjectId).toBe("");
    expect(localRouter.currentRoute.value.query).toEqual({
      studyId: "CADENCE-202",
    });
    barWrapper.unmount();
  });

  it("drops stale node on #participants-site switch in StudyCanvasView and renders Site SITE-102 in #canvas-zoom-path (Req 2, AC 1 & AC 2)", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["CRA"];
    authStore.currentPersona = "cra_monitor";
    authStore.hasAllStudiesScope = true;

    vi.spyOn(kernelApi, "listStudies").mockResolvedValue([
      {
        ref: "study:11111111-1111-4111-8111-000000000101@1",
        code: "CADENCE-101",
        title: "Cadence Phase II Trial",
        phase: "PHASE_2",
        status: "ACTIVE",
        mask: false,
      },
    ] as never);
    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([
      {
        ref: "site:22222222-2222-4222-8222-000000000101@1",
        code: "SITE-101",
        name: "Riverside University Hospital",
        country_code: "US",
        status: "ACTIVE",
      },
      {
        ref: "site:22222222-2222-4222-8222-000000000102@1",
        code: "SITE-102",
        name: "Metro General Hospital",
        country_code: "US",
        status: "ACTIVE",
      },
    ] as never);
    vi.spyOn(executionApi, "listSubjects").mockImplementation(
      async ({ siteId, limit = 50, offset = 0 } = {} as never) => {
        const all = [SUBJECT_101_SUMMARY, SUBJECT_102_SUMMARY];
        const items = siteId ? all.filter((p) => p.site_id === siteId) : all;
        return { items, total: items.length, limit, offset } as never;
      }
    );

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: StudyCanvasView,
        },
        { path: "/ecrf", name: "ecrf", component: { template: "<div />" } },
        {
          path: "/tickets",
          name: "tickets",
          component: { template: "<div />" },
        },
      ],
    });
    await localRouter.push({
      name: "study",
      params: { studyCode: "CADENCE-101" },
      query: {
        stage: "conduct",
        section: "participants",
        site: "SITE-101",
        node: `enrollment:${ENROLLMENT_101}`,
      },
    });
    await localRouter.isReady();

    const wrapper = mount(StudyCanvasView, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();

    const canvasStore = useStudyCanvasStore();
    canvasStore.knownParticipants[PARTICIPANT_101] = SUBJECT_101_SUMMARY;
    canvasStore.knownParticipantsByEnrollmentId[ENROLLMENT_101] =
      SUBJECT_101_SUMMARY;
    canvasStore.knownParticipants[PARTICIPANT_102] = SUBJECT_102_SUMMARY;
    canvasStore.knownParticipantsByEnrollmentId[ENROLLMENT_102] =
      SUBJECT_102_SUMMARY;
    canvasStore.record.enrollmentId = ENROLLMENT_101;
    canvasStore.record.subjectCode = "SUBJ-101-001";
    await flushPromises();

    expect(wrapper.find("#canvas-zoom-path").text()).toContain("Site SITE-101");

    const siteSelect = wrapper.find("#participants-site");
    expect(siteSelect.exists()).toBe(true);
    await siteSelect.setValue("SITE-102");
    await flushPromises();

    expect(localRouter.currentRoute.value.query.site).toBe("SITE-102");
    expect(localRouter.currentRoute.value.query.node).toBeUndefined();
    expect(canvasStore.record.subjectCode).toBe("");
    expect(wrapper.find("#canvas-zoom-path").text()).toContain("Site SITE-102");
    expect(wrapper.find("#canvas-zoom-path").text()).not.toContain(
      "Site SITE-101"
    );
    expect(wrapper.find("#canvas-zoom-path").text()).not.toContain(
      "SUBJ-101-001"
    );
    wrapper.unmount();
  });

  it("clears mismatched subjectId on #tickets-site-filter change, passes subject_id to listTickets, and syncs ?ref= + return link (Req 3, Req 9, AC 3)", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["CRA"];
    authStore.currentPersona = "cra_monitor";

    const listSpy = vi.spyOn(ticketsApi, "listTickets").mockResolvedValue([
      {
        id: "tkt-site-101",
        reference: "TKT-2026-0101",
        title: "SITE-101 Subject Issue",
        description: "Subject query at SITE-101",
        category: "DATA_QUERY",
        gxp_severity: "MINOR",
        priority: "MEDIUM",
        status: "OPEN",
        study_id: "CADENCE-101",
        site_id: "SITE-101",
        subject_id: "SUBJ-101-001",
        source_route: `/studies/CADENCE-101?stage=conduct&site=SITE-101&participant=enrollment:${ENROLLMENT_101}`,
        created_at: "2026-08-01T10:00:00Z",
      },
      {
        id: "tkt-site-102",
        reference: "TKT-2026-0102",
        title: "SITE-102 Site Readiness Escalation",
        description: "Site-level readiness check at SITE-102",
        category: "SITE_OPERATIONS",
        gxp_severity: "MAJOR",
        priority: "HIGH",
        status: "OPEN",
        study_id: "CADENCE-101",
        site_id: "SITE-102",
        subject_id: null,
        source_route: "/studies/CADENCE-101?stage=start&site=SITE-102",
        created_at: "2026-08-02T10:00:00Z",
      },
    ] as never);

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/tickets", name: "tickets", component: TicketsView },
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
      ],
    });
    await localRouter.push(
      "/tickets?studyId=CADENCE-101&siteId=SITE-101&subjectId=SUBJ-101-001"
    );
    await localRouter.isReady();

    const wrapper = mount(TicketsView, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();

    expect(listSpy).toHaveBeenCalledWith({
      study_id: "CADENCE-101",
      site_id: "SITE-101",
      subject_id: "SUBJ-101-001",
    });

    // Switch #tickets-site-filter to SITE-102 -> clears subjectId so site-level cards stay visible
    await wrapper.find("#tickets-site-filter").setValue("SITE-102");
    await flushPromises();

    expect(
      (wrapper.find("#tickets-subject-filter").element as HTMLInputElement)
        .value
    ).toBe("");
    expect(localRouter.currentRoute.value.query.siteId).toBe("SITE-102");
    expect(localRouter.currentRoute.value.query.subjectId).toBeUndefined();
    expect(wrapper.text()).toContain("TKT-2026-0102");

    // Opening a ticket updates ?ref= and renders Return to workspace button
    const site102Card = wrapper
      .findAll(".ticket-card")
      .find((c) => c.text().includes("TKT-2026-0102"));
    expect(site102Card).toBeDefined();
    await site102Card!.trigger("click");
    await flushPromises();

    expect(localRouter.currentRoute.value.query.ref).toBe("TKT-2026-0102");
    const returnBtn = wrapper.find("#btn-ticket-return-to-workspace");
    expect(returnBtn.exists()).toBe(true);

    const pushSpy = vi.spyOn(localRouter, "push");
    await returnBtn.trigger("click");
    await flushPromises();
    expect(pushSpy).toHaveBeenCalledWith(
      "/studies/CADENCE-101?stage=start&site=SITE-102"
    );
    wrapper.unmount();
  });

  it("syncs ?site= / ?siteId= and ?tab= across SiteActivationPanel, useScopedWorkspaceSection, SsuGreenlightConsole, StudyTrainingView, and CtmsLiveWorkspace (Req 4, Req 5, Req 6, AC 4 & AC 5)", async () => {
    const scopeStore = useClinicalScopeStore();
    vi.spyOn(executionApi, "getSiteComplianceStatus").mockResolvedValue({
      study_id: "CADENCE-101",
      site_id: "SITE-102",
      milestone: "SITE_ACTIVATION",
      is_complete: true,
      missing_documents: [],
      is_activated: false,
      activated_at: null,
      activated_by: null,
    } as never);
    vi.spyOn(ctmsApi, "listSiteMilestones").mockResolvedValue([]);
    vi.spyOn(ctmsApi, "getCountryGreenlightMatrix").mockResolvedValue([]);
    vi.spyOn(ctmsApi, "evaluateSiteGreenlight").mockResolvedValue({
      id: "gl-102",
      study_id: "CADENCE-101",
      site_id: "SITE-102",
      site_name: "Metro General Hospital",
      country_code: "US",
      is_greenlighted: false,
      overall_readiness_pct: 83,
      unfulfilled_reasons: [],
    } as never);
    vi.spyOn(ctmsApi, "listMonitoringVisits").mockResolvedValue([]);
    vi.spyOn(trainingApi, "listCurricula").mockResolvedValue([]);
    vi.spyOn(trainingApi, "listAssignments").mockResolvedValue([]);
    vi.spyOn(trainingApi, "listStudyStaff").mockResolvedValue([]);

    const ScopedSectionProbe = defineComponent({
      props: { studyCode: { type: String, default: "" } },
      setup(props) {
        const scoped = useScopedWorkspaceSection(props, {
          fallbackErrorTitle: "Error",
          fallbackErrorMessage: "Failed",
        });
        return () =>
          h(
            "button",
            {
              id: "probe-pick-site",
              onClick: () => {
                scoped.siteInput.value = "SITE-102";
                scoped.syncActiveScope(props.studyCode, "SITE-102");
              },
            },
            scoped.siteInput.value
          );
      },
    });

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
        { path: "/ctms", name: "ctms", component: CtmsLiveWorkspace },
        { path: "/ssu", name: "ssu", component: CtmsLiveWorkspace },
      ],
    });
    await localRouter.push(
      "/studies/CADENCE-101?stage=start&section=site-milestones&site=SITE-101"
    );
    await localRouter.isReady();

    // 1. useScopedWorkspaceSection inside Canvas locks studyCode and writes ?site=SITE-102
    const probeWrapper = mount(ScopedSectionProbe, {
      props: { studyCode: "CADENCE-101" },
      global: { plugins: [pinia, localRouter] },
    });
    await probeWrapper.find("#probe-pick-site").trigger("click");
    await flushPromises();
    expect(localRouter.currentRoute.value.query.site).toBe("SITE-102");
    expect(localRouter.currentRoute.value.query.studyId).toBeUndefined();
    expect(scopeStore.activeSiteId).toBe("SITE-102");
    probeWrapper.unmount();

    // 2. SiteActivationPanel inside Canvas updates ?site=SITE-102
    await localRouter.replace(
      "/studies/CADENCE-101?stage=start&section=site-activation&site=SITE-101"
    );
    const sapWrapper = mount(SiteActivationPanel, {
      props: { studyCode: "CADENCE-101", siteId: "SITE-101" },
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();
    await sapWrapper.find("#site-activation-site").setValue("SITE-102");
    await sapWrapper.find("#site-activation-scope").trigger("submit");
    await flushPromises();
    expect(localRouter.currentRoute.value.query.site).toBe("SITE-102");
    expect(localRouter.currentRoute.value.query.studyId).toBeUndefined();
    sapWrapper.unmount();

    // 3. StudyTrainingView inside Canvas renders #training-site-filter and updates ?site=SITE-102
    await localRouter.replace(
      "/studies/CADENCE-101?stage=start&section=training&site=SITE-101"
    );
    const trainingCanvasWrapper = mount(StudyTrainingView, {
      props: { studyId: "CADENCE-101", siteId: "SITE-101" },
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();
    const canvasTrainingSiteFilter = trainingCanvasWrapper.find(
      "#training-site-filter"
    );
    expect(canvasTrainingSiteFilter.exists()).toBe(true);
    await canvasTrainingSiteFilter.setValue("SITE-102");
    await canvasTrainingSiteFilter.trigger("change");
    await flushPromises();
    expect(localRouter.currentRoute.value.query.site).toBe("SITE-102");
    expect(scopeStore.activeSiteId).toBe("SITE-102");
    trainingCanvasWrapper.unmount();

    // 4. SsuGreenlightConsole syncs site selection to URL query and workspaceScope
    await localRouter.push("/ssu?studyId=CADENCE-101&siteId=SITE-101");
    const ssuWrapper = mount(SsuGreenlightConsole, {
      props: { initialViewMode: "single" },
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();
    await ssuWrapper.find("#ssu-site-id").setValue("SITE-102");
    await ssuWrapper.find("#ssu-site-id").trigger("change");
    await flushPromises();
    expect(localRouter.currentRoute.value.query.siteId).toBe("SITE-102");
    expect(scopeStore.activeSiteId).toBe("SITE-102");
    ssuWrapper.unmount();

    // 5. CtmsLiveWorkspace writes ?tab= on tab switch and restores it on reload
    vi.stubEnv("VITE_DEMO_MODE", "false");
    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      {
        ref: "Study:22222222-2222-4222-8222-222222222101@1",
        code: "CADENCE-101",
        title: "Cadence 101",
        phase: "PHASE_3",
        sponsor_ref: "Organization:11111111-1111-4111-8111-111111111111@1",
        sponsor_code: "CADENCE",
        sponsor_name: "Cadence Bio",
        site_count: 1,
      },
    ]);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([
      {
        ref: "Site:33333333-3333-4333-8333-333333333102@1",
        code: "SITE-102",
        name: "Metro General Hospital",
        country: "US",
        institution_ref: "Organization:44444444-4444-4444-8444-444444444102@1",
        institution_code: "MGH",
        institution_name: "Metro General Hospital",
        is_active: true,
        linked_study_count: 1,
      },
    ]);
    vi.spyOn(atlasApi, "listDelegations").mockResolvedValue([]);
    await localRouter.push("/ctms?studyId=CADENCE-101&siteId=SITE-102");
    const ctmsLiveWrapper = mount(CtmsLiveWorkspace, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();

    const delegationTab = ctmsLiveWrapper
      .findAll("[role='tab']")
      .find((t) => t.text().includes("Delegation"));
    expect(delegationTab).toBeDefined();
    await delegationTab!.trigger("click");
    await flushPromises();
    expect(localRouter.currentRoute.value.query.tab).toBe("delegation");
    ctmsLiveWrapper.unmount();

    // Remount on /ssu?tab=delegation (simulating reload / role-split redirect)
    await localRouter.push(
      "/ssu?studyId=CADENCE-101&siteId=SITE-102&tab=delegation"
    );
    const ssuLiveReloaded = mount(CtmsLiveWorkspace, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();
    const activeTabEl = ssuLiveReloaded.find(
      "[role='tab'][aria-selected='true']"
    );
    expect(activeTabEl.text()).toContain("Delegation");
    ssuLiveReloaded.unmount();
  });

  it("hydrates #knowledge-study-filter, #knowledge-site-filter, and #knowledge-subject-filter from workspaceScope and filters SOP articles by all three fields (Req 7, AC 6)", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Admin"];
    authStore.currentPersona = "super_admin";

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-102",
      subjectId: "SUBJ-102-001",
    });

    vi.spyOn(knowledgeService, "listCategories").mockResolvedValue([
      {
        id: "cat-ops",
        name: "Clinical Operations",
        slug: "clinical-ops",
        description: "Ops",
        persona_visibility: ["all"],
        is_deleted: false,
      },
    ] as never);
    vi.spyOn(knowledgeService, "listArticles").mockResolvedValue([
      {
        id: "sop-global",
        title: "SOP-GLOBAL-01: General Conduct Guidance",
        slug: "sop-global-01",
        category_id: "cat-ops",
        status: "PUBLISHED",
        tags: ["conduct"],
        body_markdown: "## Global guidance",
        body_html: "<h2>Global guidance</h2>",
      },
      {
        id: "sop-match-all",
        title: "SOP-102-SUBJ: SITE-102 Participant Protocol Addendum",
        slug: "sop-102-subj",
        category_id: "cat-ops",
        status: "PUBLISHED",
        study_id: "CADENCE-101",
        site_id: "SITE-102",
        subject_id: "SUBJ-102-001",
        tags: ["site-102"],
        body_markdown: "## Scoped guidance",
        body_html: "<h2>Scoped guidance</h2>",
      },
      {
        id: "sop-other-site",
        title: "SOP-101-ONLY: SITE-101 Local Lab Handling",
        slug: "sop-101-only",
        category_id: "cat-ops",
        status: "PUBLISHED",
        study_id: "CADENCE-101",
        site_id: "SITE-101",
        tags: ["site-101"],
        body_markdown: "## Site 101 guidance",
        body_html: "<h2>Site 101 guidance</h2>",
      },
      {
        id: "sop-other-subject",
        title: "SOP-SUBJ-999: Other Subject Cohort Instructions",
        slug: "sop-subj-999",
        category_id: "cat-ops",
        status: "PUBLISHED",
        study_id: "CADENCE-101",
        site_id: "SITE-102",
        subject_id: "SUBJ-102-999",
        tags: ["cohort"],
        body_markdown: "## Other subject",
        body_html: "<h2>Other subject</h2>",
      },
    ] as never);

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/knowledge", name: "knowledge", component: KnowledgeView },
      ],
    });
    await localRouter.push("/knowledge");
    await localRouter.isReady();

    const wrapper = mount(KnowledgeView, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();

    expect(
      (wrapper.find("#knowledge-study-filter").element as HTMLInputElement)
        .value
    ).toBe("CADENCE-101");
    expect(
      (wrapper.find("#knowledge-site-filter").element as HTMLInputElement).value
    ).toBe("SITE-102");
    expect(
      (wrapper.find("#knowledge-subject-filter").element as HTMLInputElement)
        .value
    ).toBe("SUBJ-102-001");

    const listText = wrapper.find("#knowledge-article-list-panel").text();
    expect(listText).toContain("SOP-GLOBAL-01");
    expect(listText).toContain("SOP-102-SUBJ");
    expect(listText).not.toContain("SOP-101-ONLY");
    expect(listText).not.toContain("SOP-SUBJ-999");
    wrapper.unmount();
  });

  it("resolves enrollment:<uuid> on escalation, preserves unmangled source_route, filters drawer tickets by subject_id, and navigates back via Return to workspace (Req 8, Req 9, AC 7)", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["CRC"];
    authStore.currentPersona = "site_crc";
    authStore.assignedStudies = ["CADENCE-101"];
    authStore.assignedSites = ["SITE-102"];

    const canvasStore = useStudyCanvasStore();
    canvasStore.openStudy("CADENCE-101");
    canvasStore.knownParticipantsByEnrollmentId[ENROLLMENT_102] =
      SUBJECT_102_SUMMARY;

    const sourceCanvasUrl = `/studies/CADENCE-101?stage=conduct&site=SITE-102&participant=enrollment:${ENROLLMENT_102}`;
    const knowledgeStore = useKnowledgeStore();
    vi.spyOn(knowledgeService, "resolveContextualHelp").mockResolvedValue({
      primary_article: {
        id: "sop-conduct-1",
        title: "SOP-STD-102: Clinical Canvas Conduct",
        status: "PUBLISHED",
        version_label: "1.0",
        body_html: "<p>Guidance</p>",
      },
      related_articles: [],
    } as never);

    const listSpy = vi.spyOn(ticketsApi, "listTickets").mockResolvedValue([
      {
        id: "tkt-enr-102",
        reference: "TKT-2026-0446",
        title: "Visit window query for SUBJ-102-001",
        description: "Checking visit window tolerance",
        status: "OPEN",
        priority: "MEDIUM",
        gxp_severity: "MINOR",
        assigned_queue: "SUBJECT_MANAGEMENT_RTSM",
        study_id: "CADENCE-101",
        site_id: "SITE-102",
        subject_id: "SUBJ-102-001",
        source_route: sourceCanvasUrl,
      },
    ] as never);
    vi.spyOn(ticketsApi, "getTicket").mockResolvedValue({
      id: "tkt-enr-102",
      reference: "TKT-2026-0446",
      title: "Visit window query for SUBJ-102-001",
      description: "Checking visit window tolerance",
      status: "OPEN",
      priority: "MEDIUM",
      gxp_severity: "MINOR",
      assigned_queue: "SUBJECT_MANAGEMENT_RTSM",
      study_id: "CADENCE-101",
      site_id: "SITE-102",
      subject_id: "SUBJ-102-001",
      source_route: sourceCanvasUrl,
    } as never);

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
        {
          path: "/tickets",
          name: "tickets",
          component: { template: "<div />" },
        },
      ],
    });
    await localRouter.push(sourceCanvasUrl);
    await localRouter.isReady();

    await knowledgeStore.fetchContextualHelp(sourceCanvasUrl, "site_crc");
    expect(knowledgeStore.activeRouteScope).toEqual({
      pathname: "/studies/CADENCE-101",
      study_id: "CADENCE-101",
      site_id: "SITE-102",
      subject_id: "SUBJ-102-001",
    });

    const payload = knowledgeStore.prepareEscalation({
      route: sourceCanvasUrl,
    }) as Record<string, string | null> | null;
    expect(payload).not.toBeNull();
    expect(payload!.study_id).toBe("CADENCE-101");
    expect(payload!.site_id).toBe("SITE-102");
    expect(payload!.subject_id).toBe("SUBJ-102-001");
    expect(payload!.source_route).toBe(sourceCanvasUrl);
    expect(payload!.source_route).not.toContain("REF-");
    expect(payload!.title).toContain("REF-04468158");
    knowledgeStore.cancelEscalation();

    // Verify allowlist rejects external or subject-portal routes
    expect(
      sanitizeInternalSourceRoute("https://evil.example/phish")
    ).toBeNull();
    expect(sanitizeInternalSourceRoute("//evil.example/phish")).toBeNull();
    expect(sanitizeInternalSourceRoute("/subject-portal/home")).toBeNull();

    knowledgeStore.openDrawer("tickets");
    const wrapper = mount(ContextualHelpDrawer, {
      global: { plugins: [pinia, localRouter] },
    });
    await flushPromises();

    expect(listSpy).toHaveBeenCalledWith({
      study_id: "CADENCE-101",
      site_id: "SITE-102",
      subject_id: "SUBJ-102-001",
    });
    expect(wrapper.find(".tickets-scope-value").text()).toContain(
      "Study CADENCE-101 · Site SITE-102 · Subject SUBJ-102-001"
    );

    await wrapper.find(".drawer-ticket-card").trigger("click");
    await flushPromises();

    const returnBtn = wrapper.find("#btn-drawer-return-to-workspace");
    expect(returnBtn.exists()).toBe(true);
    const pushSpy = vi.spyOn(localRouter, "push");
    await returnBtn.trigger("click");
    await flushPromises();

    expect(knowledgeStore.isOpen).toBe(false);
    expect(pushSpy).toHaveBeenCalledWith(sourceCanvasUrl);
    wrapper.unmount();
  });

  it("preserves authorized scope across persona switches, reloads Canvas participants, and redirects site_crc from /ctms to scoped /ssu (Req 10, AC 8)", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.isDemoMode = true;
    authStore.rawRoles = ["Sponsor Admin", "CRA", "CRC"];
    authStore.currentPersona = "cra_monitor";
    authStore.assignedStudies = ["CADENCE-101"];
    authStore.assignedSites = ["SITE-101", "SITE-102"];

    const listSubjectsSpy = vi
      .spyOn(executionApi, "listSubjects")
      .mockResolvedValue({
        items: [SUBJECT_101_SUMMARY],
        total: 1,
        limit: 50,
        offset: 0,
      } as never);
    vi.spyOn(kernelApi, "listStudies").mockResolvedValue([
      {
        ref: "study:11111111-1111-4111-8111-000000000101@1",
        code: "CADENCE-101",
        title: "Cadence Phase II Trial",
        phase: "PHASE_2",
        status: "ACTIVE",
        mask: false,
      },
    ] as never);
    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([
      {
        ref: "site:22222222-2222-4222-8222-000000000101@1",
        code: "SITE-101",
        name: "Riverside University Hospital",
        country_code: "US",
        status: "ACTIVE",
      },
    ] as never);

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: StudyCanvasView,
          meta: { requiresAuth: true },
        },
        {
          path: "/ctms",
          name: "ctms",
          component: CtmsView,
          meta: {
            requiresAuth: true,
            requiresRole: [
              "cra",
              "monitor",
              "data_manager",
              "sponsor_admin",
              "unblinded_statistician",
              "pharmacist",
              "trial_coordinator",
            ],
          },
        },
        {
          path: "/ssu",
          name: "ssu",
          component: { template: "<div />" },
          meta: {
            requiresAuth: true,
            requiresRole: [
              "cra",
              "monitor",
              "data_manager",
              "sponsor_admin",
              "site_investigator",
              "crc",
              "trial_coordinator",
              "unblinded_statistician",
              "pharmacist",
            ],
          },
        },
        { path: "/ecrf", name: "ecrf", component: EcrfView },
        {
          path: "/forbidden",
          name: "forbidden",
          component: { template: "<div />" },
        },
      ],
    });
    await localRouter.push(
      "/ctms?studyId=CADENCE-101&siteId=SITE-101&tab=greenlight"
    );
    await localRouter.isReady();

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
    });

    const shellWrapper = mount(AppShell, {
      global: { plugins: [pinia, localRouter] },
      slots: { default: () => h("div") },
    });
    await flushPromises();

    const personaSelect = shellWrapper.find("#persona-select");
    expect(personaSelect.exists()).toBe(true);
    await personaSelect.setValue("site_crc");
    await flushPromises();

    // Redirected to scoped /ssu rather than /forbidden while preserving authorized studyId, siteId, and tab!
    expect(localRouter.currentRoute.value.path).toBe("/ssu");
    expect(localRouter.currentRoute.value.query).toMatchObject({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      tab: "greenlight",
    });
    expect(useClinicalScopeStore().activeStudyId).toBe("CADENCE-101");
    expect(useClinicalScopeStore().activeSiteId).toBe("SITE-101");
    shellWrapper.unmount();

    // Switching persona on /studies/CADENCE-101 keeps authorized scope and reloads Canvas participants
    await localRouter.push(
      "/studies/CADENCE-101?stage=conduct&section=participants&site=SITE-101"
    );
    const canvasShellWrapper = mount(AppShell, {
      global: { plugins: [pinia, localRouter] },
      slots: { default: () => h(StudyCanvasView) },
    });
    await flushPromises();
    const callsBeforeSwitch = listSubjectsSpy.mock.calls.length;
    expect(callsBeforeSwitch).toBeGreaterThan(0);

    await canvasShellWrapper.find("#persona-select").setValue("cra_monitor");
    await flushPromises();

    expect(localRouter.currentRoute.value.path).toBe("/studies/CADENCE-101");
    expect(localRouter.currentRoute.value.query.site).toBe("SITE-101");
    expect(listSubjectsSpy.mock.calls.length).toBeGreaterThan(
      callsBeforeSwitch
    );
    canvasShellWrapper.unmount();
  });

  it("removes legacy participant-bearing URL aliases on an explicit subject clear when study and site stay unchanged so re-reading the URL does not restore the selection", async () => {
    const scopeStore = useClinicalScopeStore();
    const canvasStore = useStudyCanvasStore();
    const knowledgeStore = useKnowledgeStore();

    canvasStore.openStudy("CADENCE-101");
    canvasStore.knownParticipants[PARTICIPANT_101] = SUBJECT_101_SUMMARY;
    canvasStore.knownParticipantsByEnrollmentId[ENROLLMENT_101] =
      SUBJECT_101_SUMMARY;
    canvasStore.record.subjectCode = "SUBJ-101-001";
    canvasStore.record.enrollmentId = ENROLLMENT_101;

    const localRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/tickets",
          name: "tickets",
          component: { template: "<div />" },
        },
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
      ],
    });

    // 1. Standalone route where canonical `subjectId` is already absent, study/site stay unchanged,
    //    and legacy aliases (`subject`, `subject_id`, `participant`, `enrollmentId`, `node=enrollment:...`) exist.
    await localRouter.push({
      path: "/tickets",
      query: {
        studyId: "CADENCE-101",
        siteId: "SITE-101",
        subject: "SUBJ-101-001",
        subject_id: "SUBJ-101-001",
        participant: "SUBJ-101-001",
        enrollmentId: ENROLLMENT_101,
        node: `enrollment:${ENROLLMENT_101}`,
        tab: "triage",
      },
    });
    await localRouter.isReady();

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "SUBJ-101-001",
    });
    expect(readRouteScopeQuery(localRouter.currentRoute.value).subjectId).toBe(
      "SUBJ-101-001"
    );

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "",
      router: localRouter,
      route: localRouter.currentRoute.value,
      syncRouteQuery: true,
    });
    await flushPromises();

    expect(localRouter.currentRoute.value.query).toEqual({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      tab: "triage",
    });
    expect(scopeStore.activeSubjectId).toBe("");
    expect(canvasStore.record.subjectCode).toBe("");

    // Re-reading the URL across all scope readers does not restore the cleared participant
    const rereadStandaloneQuery = readRouteScopeQuery(
      localRouter.currentRoute.value
    );
    expect(rereadStandaloneQuery).toMatchObject({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "",
    });
    const hydratedStandalone = resolveHydratedWorkspaceScope(
      localRouter.currentRoute.value
    );
    expect(
      resolveHydratedSubjectScope(
        localRouter.currentRoute.value,
        hydratedStandalone
      )
    ).toBe("");
    const standaloneNavScope = resolveWorkspaceNavigationScope(
      localRouter.currentRoute.value,
      canvasStore,
      scopeStore
    );
    expect(standaloneNavScope.subjectCode).toBe("");
    expect(standaloneNavScope.participantRef).toBe("");
    expect(standaloneNavScope.enrollmentId).toBe("");

    knowledgeStore.rawRoute = localRouter.currentRoute.value.fullPath;
    expect(knowledgeStore.activeRouteScope.subject_id).toBe("");

    // 2. Clinical Canvas route where canonical `participant` is already absent, study/site stay unchanged,
    //    and `subject` / `subjectId` / `subject_id` / `enrollmentId` / `node=participant:<uuid>` are present.
    await localRouter.push({
      name: "study",
      params: { studyCode: "CADENCE-101" },
      query: {
        stage: "conduct",
        section: "participants",
        site: "SITE-101",
        subject: "SUBJ-101-001",
        subjectId: "SUBJ-101-001",
        subject_id: "SUBJ-101-001",
        enrollmentId: ENROLLMENT_101,
        node: `participant:${PARTICIPANT_101}`,
      },
    });

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "SUBJ-101-001",
    });
    expect(
      resolveWorkspaceNavigationScope(
        localRouter.currentRoute.value,
        canvasStore,
        scopeStore
      ).subjectCode
    ).toBe("SUBJ-101-001");

    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "",
      router: localRouter,
      route: localRouter.currentRoute.value,
      syncRouteQuery: true,
    });
    await flushPromises();

    expect(localRouter.currentRoute.value.query).toEqual({
      stage: "conduct",
      section: "participants",
      site: "SITE-101",
    });

    const canvasNavScope = resolveWorkspaceNavigationScope(
      localRouter.currentRoute.value,
      canvasStore,
      scopeStore
    );
    expect(canvasNavScope.studyCode).toBe("CADENCE-101");
    expect(canvasNavScope.siteId).toBe("SITE-101");
    expect(canvasNavScope.subjectCode).toBe("");
    expect(canvasNavScope.participantRef).toBe("");
    expect(canvasNavScope.enrollmentId).toBe("");
    expect(readRouteScopeQuery(localRouter.currentRoute.value).subjectId).toBe(
      ""
    );
    expect(
      resolveHydratedSubjectScope(
        localRouter.currentRoute.value,
        resolveHydratedWorkspaceScope(localRouter.currentRoute.value)
      )
    ).toBe("");
    knowledgeStore.rawRoute = localRouter.currentRoute.value.fullPath;
    expect(knowledgeStore.activeRouteScope.subject_id).toBe("");

    // Non-participant `node` values (e.g. `site:SITE-101`) remain intact when clearing participant aliases
    await localRouter.push({
      name: "study",
      params: { studyCode: "CADENCE-101" },
      query: {
        stage: "startup",
        section: "sites",
        site: "SITE-101",
        subject: "SUBJ-101-001",
        node: "site:SITE-101",
      },
    });
    syncWorkspaceScope({
      studyId: "CADENCE-101",
      siteId: "SITE-101",
      subjectId: "",
      router: localRouter,
      route: localRouter.currentRoute.value,
      syncRouteQuery: true,
    });
    await flushPromises();
    expect(localRouter.currentRoute.value.query).toEqual({
      stage: "startup",
      section: "sites",
      site: "SITE-101",
      node: "site:SITE-101",
    });
  });
});
