import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { createI18n } from "vue-i18n";
import en from "../../src/locales/en.json";
import { executionApi } from "../../src/api/executionApi";
import { ecrfFormsApi } from "../../src/api/ecrfFormsApi";
import { ecrfQueriesApi } from "../../src/api/ecrfQueriesApi";
import { kernelApi } from "../../src/api/kernelApi";
import { useAuthStore } from "../../src/stores/auth";
import { useClinicalScopeStore } from "../../src/stores/clinicalScope";
import { useStudyCanvasStore } from "../../src/stores/studyCanvas";
import ConfirmationDialogHost from "../../src/components/ConfirmationDialogHost.vue";
import ParticipantFormsPanel from "../../src/components/canvas/ParticipantFormsPanel.vue";
import StudyCanvasView from "../../src/views/StudyCanvasView.vue";
import EcrfLiveWorkspace from "../../src/views/EcrfLiveWorkspace.vue";

const PARTICIPANT_ID = "0192f3c4-5e6a-7b8c-9d0e-000000000201";
const SITELESS_PARTICIPANT_ID = "0192f3c4-5e6a-7b8c-9d0e-000000000202";
const ENROLLMENT_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000e201";
const PROTOCOL_VERSION_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000b201";
const STUDY_REF = "study:0192f3c4-5e6a-7b8c-9d0e-000000009911";
const SITE_REF = "study_site:0192f3c4-5e6a-7b8c-9d0e-000000009912";
const VERSION_REF = `protocol_version:${PROTOCOL_VERSION_ID}`;

const ENROLLED_PARTICIPANT = {
  id: PARTICIPANT_ID,
  subject_id: "SUBJ-201",
  study_id: "CADENCE-201",
  site_id: "SITE-201",
  status: "ACTIVE",
  active_protocol_version: "1.0",
  enrollment_index: 1,
};

const SITELESS_PARTICIPANT = {
  id: SITELESS_PARTICIPANT_ID,
  subject_id: "SUBJ-SITELESS",
  study_id: "CADENCE-201",
  site_id: "",
  status: "SCREENING",
  active_protocol_version: "1.0",
  enrollment_index: null,
};

function makeSoaResponse() {
  return {
    version: VERSION_REF,
    content_hash: "sha256:soa-201",
    hash: "sha256:soa-201",
    title: "CADENCE-201 Protocol v1.0",
    epochs: [
      {
        epoch_id: "epoch.treatment",
        name: "Treatment",
        order: 0,
        first_column: 0,
        column_count: 2,
      },
    ],
    columns: [
      {
        activity_id: "pa.baseline",
        name: "Baseline",
        epoch_id: "epoch.treatment",
        study_day: 1,
        window_before: 0,
        window_after: 1,
        repeating: false,
        locations: [],
        footnotes: [],
      },
      {
        activity_id: "pa.week4",
        name: "Week 4",
        epoch_id: "epoch.treatment",
        study_day: 28,
        window_before: 3,
        window_after: 3,
        repeating: false,
        locations: [],
        footnotes: [],
      },
    ],
    rows: [
      {
        collection_spec_id: "cs.vitals",
        name: "Vital Signs",
        item_ids: ["systolic_bp"],
        concepts: ["concept:systolic_bp@1"],
        columns: [0, 1],
        frequency: 2,
        repeating: true,
        footnotes: [],
      },
    ],
    footnotes: [],
  };
}

function makeEnrollmentScheduleResponse() {
  return {
    enrollment_ref: `enrollment:${ENROLLMENT_ID}@1`,
    study_ref: STUDY_REF,
    study_site_ref: SITE_REF,
    site_code: "SITE-201",
    country: "US",
    enrollment_status: "Enrolled",
    status_since: "2026-03-01T09:00:00Z",
    reference_date: "2026-03-01",
    as_of_date: "2026-03-01",
    governance_status: "Effective",
    latest_study_version_status: "Approved",
    guidance: null,
    governing_version: {
      protocol_version_ref: VERSION_REF,
      number: 1,
      effectivity_ref: "effectivity:201",
      level: "StudySite",
    },
    effective_versions: [
      {
        protocol_version_ref: VERSION_REF,
        number: 1,
        effectivity_ref: "effectivity:201",
        level: "StudySite",
      },
    ],
    schedule: makeSoaResponse(),
    expected_visits: [
      {
        activity_id: "pa.baseline",
        name: "Baseline",
        epoch_id: "epoch.treatment",
        epoch_order: 0,
        study_day: 1,
        window_before: 0,
        window_after: 1,
        target_date: "2026-03-01",
        window_start: "2026-03-01",
        window_end: "2026-03-02",
        window_status: "Open",
      },
      {
        activity_id: "pa.week4",
        name: "Week 4",
        epoch_id: "epoch.treatment",
        epoch_order: 0,
        study_day: 28,
        window_before: 3,
        window_after: 3,
        target_date: "2026-03-28",
        window_start: "2026-03-25",
        window_end: "2026-03-31",
        window_status: "NotYetOpen",
      },
    ],
  };
}

function setupCommonSpies() {
  const listStudySitesSpy = vi
    .spyOn(kernelApi, "listStudySites")
    .mockResolvedValue([
      {
        ref: `${SITE_REF}@1`,
        study_site_id: "0192f3c4-5e6a-7b8c-9d0e-000000009912",
        study_site_ref: SITE_REF,
        study_ref: `${STUDY_REF}@1`,
        site_ref: "site:0192f3c4-5e6a-7b8c-9d0e-000000009913@1",
        site_code: "SITE-201",
        site_name: "Boston Site",
        country: "US",
        institution_ref: "organization:0192f3c4-5e6a-7b8c-9d0e-000000009914@1",
        institution_code: "INST-201",
        institution_name: "Boston Medical",
        status: "Active",
        effective_versions: [
          {
            protocol_version_ref: VERSION_REF,
            number: 1,
            effectivity_ref: "effectivity:201",
            level: "StudySite",
          },
        ],
      },
    ] as never);

  const getSoaSpy = vi
    .spyOn(kernelApi, "getScheduleOfActivities")
    .mockResolvedValue(makeSoaResponse() as never);

  const getEnrollmentScheduleSpy = vi
    .spyOn(kernelApi, "getEnrollmentSchedule")
    .mockResolvedValue(makeEnrollmentScheduleResponse() as never);

  vi.spyOn(kernelApi, "search").mockImplementation(async (query) => {
    const raw = typeof query === "string" ? query : query.text;
    if (raw === "CADENCE-201") {
      return [
        {
          ref: `${STUDY_REF}@1`,
          kind: "study",
          title: "CADENCE-201 Study",
          code: "CADENCE-201",
          detail: null,
          exact_code: true,
          rank: 1,
        },
      ];
    }
    return [];
  });

  vi.spyOn(kernelApi, "listProtocolVersions").mockResolvedValue([
    {
      ref: VERSION_REF,
      study: STUDY_REF,
      number: 1,
      parent_version: null,
      status: "Approved",
      content_hash: "sha256:v1",
      amendment_intent: null,
      approval_attestation: null,
      withdrawal_reason: null,
      mask: null,
    },
  ]);

  vi.spyOn(kernelApi, "lookupEnrollment").mockImplementation(
    async ({ studyCode, subjectCode }) => {
      if (studyCode === "CADENCE-201" && subjectCode === "SUBJ-201") {
        return {
          study_ref: STUDY_REF,
          study_code: "CADENCE-201",
          study_title: "CADENCE-201 Study",
          study_site_ref: SITE_REF,
          site_code: "SITE-201",
          site_title: "SITE-201",
          enrollment_ref: `enrollment:${ENROLLMENT_ID}@1`,
          subject_code: "SUBJ-201",
          status: "Enrolled",
        };
      }
      throw Object.assign(new Error("Not found"), { status: 404 });
    }
  );

  vi.spyOn(kernelApi, "getChildren").mockResolvedValue([]);
  vi.spyOn(kernelApi, "listProposals").mockResolvedValue([]);
  vi.spyOn(ecrfFormsApi, "listForEnrollment").mockResolvedValue([] as never);
  vi.spyOn(ecrfQueriesApi, "listForEnrollment").mockResolvedValue([]);

  return { listStudySitesSpy, getSoaSpy, getEnrollmentScheduleSpy };
}

function seedAuthenticatedCrc(pinia: ReturnType<typeof createPinia>) {
  setActivePinia(pinia);
  const auth = useAuthStore();
  auth.setAuth({
    authenticated: true,
    token: "token-crc-gate",
    tokenParsed: {
      sub: "crc-gate",
      tenant_id: "tenant-1",
      realm_access: { roles: ["crc"] },
    },
  });
}

describe("Schedule fallback gating across Clinical Canvas and live eCRF workspaces", () => {
  beforeEach(() => {
    localStorage.clear();
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it("skips listStudySites and getScheduleOfActivities when ParticipantRecord, ParticipantFormsPanel, or CanvasFormWorkspace has a resolved enrollmentId", async () => {
    const pinia = createPinia();
    seedAuthenticatedCrc(pinia);
    const { listStudySitesSpy, getSoaSpy, getEnrollmentScheduleSpy } =
      setupCommonSpies();

    vi.spyOn(executionApi, "listSubjects").mockResolvedValue({
      items: [ENROLLED_PARTICIPANT],
      total: 1,
      limit: 50,
      offset: 0,
    } as never);

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: StudyCanvasView,
        },
      ],
    });

    await router.push("/studies/CADENCE-201?section=participants");
    await router.isReady();

    const wrapper = mount(
      {
        components: { ConfirmationDialogHost },
        template: "<router-view /><ConfirmationDialogHost />",
      },
      { global: { plugins: [pinia, router] }, attachTo: document.body }
    );
    await flushPromises();

    await wrapper.find("#participant-SUBJ-201").trigger("click");
    await flushPromises();
    listStudySitesSpy.mockClear();
    getSoaSpy.mockClear();
    getEnrollmentScheduleSpy.mockClear();

    await wrapper.find("#inspector-open-record").trigger("click");
    await flushPromises();

    expect(wrapper.find("#casebook-matrix").exists()).toBe(true);
    expect(wrapper.find("#casebook-matrix").text()).toContain("2026-03-01");
    expect(getEnrollmentScheduleSpy).toHaveBeenCalledTimes(1);
    expect(listStudySitesSpy).not.toHaveBeenCalled();
    expect(getSoaSpy).not.toHaveBeenCalled();

    // Navigate into CanvasFormWorkspace (form=new) for the same enrolled participant
    await router.push({
      name: "study",
      params: { studyCode: "CADENCE-201" },
      query: {
        stage: "conduct",
        participant: `participant:${PARTICIPANT_ID}`,
        form: "new",
        spec: "cs.vitals",
        visit: "pa.baseline",
      },
    });
    await flushPromises();

    expect(wrapper.find("#ecrf-form-new").exists()).toBe(true);
    expect(listStudySitesSpy).not.toHaveBeenCalled();
    expect(getSoaSpy).not.toHaveBeenCalled();

    wrapper.unmount();
  });

  it("skips listStudySites and getScheduleOfActivities in EcrfLiveWorkspace when enrollmentId is resolved", async () => {
    const pinia = createPinia();
    seedAuthenticatedCrc(pinia);
    const { listStudySitesSpy, getSoaSpy, getEnrollmentScheduleSpy } =
      setupCommonSpies();

    vi.spyOn(executionApi, "listSubjects").mockResolvedValue({
      items: [ENROLLED_PARTICIPANT],
      total: 1,
      limit: 50,
      offset: 0,
    } as never);

    const scopeStore = useClinicalScopeStore();
    scopeStore.activeStudyId = "CADENCE-201";
    scopeStore.activeSiteId = "SITE-201";
    scopeStore.activeSubjectId = "SUBJ-201";
    scopeStore.subjects = [
      {
        id: "SUBJ-201",
        siteId: "SITE-201",
        status: "ACTIVE",
        active_protocol_version: "1.0",
        isGated: false,
      },
    ];

    const i18n = createI18n({
      legacy: false,
      locale: "en",
      messages: { en },
    });
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/ecrf",
          name: "ecrf",
          component: EcrfLiveWorkspace,
        },
      ],
    });

    await router.push({
      name: "ecrf",
      query: {
        studyId: "CADENCE-201",
        subjectId: "SUBJ-201",
        enrollmentId: ENROLLMENT_ID,
      },
    });
    await router.isReady();

    const wrapper = mount(EcrfLiveWorkspace, {
      global: { plugins: [pinia, router, i18n] },
    });
    await flushPromises();

    expect(getEnrollmentScheduleSpy).toHaveBeenCalled();
    expect(listStudySitesSpy).not.toHaveBeenCalled();
    expect(getSoaSpy).not.toHaveBeenCalled();

    wrapper.unmount();
  });

  it("falls back to findStudyScheduleOptions when enrollmentId is absent for siteless participants and launchers", async () => {
    const pinia = createPinia();
    seedAuthenticatedCrc(pinia);
    const { listStudySitesSpy, getSoaSpy, getEnrollmentScheduleSpy } =
      setupCommonSpies();

    const panelRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
      ],
    });
    await panelRouter.push("/studies/CADENCE-201");
    await panelRouter.isReady();

    // 1. Pre-enrollment ParticipantFormsPanel fallback (siteCode present -> listStudySites + getScheduleOfActivities)
    const panelWrapper = mount(ParticipantFormsPanel, {
      props: {
        studyCode: "CADENCE-201",
        subjectCode: "SUBJ-SITELESS",
        siteCode: "SITE-201",
        enrollmentId: null,
        enrollmentLoading: false,
        formLocation: (formId: string) => ({
          name: "study",
          params: { studyCode: "CADENCE-201" },
          query: { form: formId },
        }),
        newFormCellLocation: (specId: string, visitId?: string | null) => ({
          name: "study",
          params: { studyCode: "CADENCE-201" },
          query: { form: "new", spec: specId, visit: visitId ?? undefined },
        }),
      },
      global: { plugins: [pinia, panelRouter] },
    });
    await flushPromises();

    expect(getEnrollmentScheduleSpy).not.toHaveBeenCalled();
    expect(listStudySitesSpy).toHaveBeenCalledTimes(1);
    expect(getSoaSpy).toHaveBeenCalledTimes(1);
    const canvasStore = useStudyCanvasStore();
    expect(
      canvasStore.getScheduleFor("CADENCE-201", "SITE-201")
    ).not.toBeNull();
    panelWrapper.unmount();

    // 2. Siteless CanvasFormWorkspace launcher fallback (siteCode empty -> study-level SoA via findStudyScheduleOptions)
    vi.spyOn(executionApi, "listSubjects").mockResolvedValue({
      items: [SITELESS_PARTICIPANT],
      total: 1,
      limit: 50,
      offset: 0,
    } as never);

    const freshPinia = createPinia();
    seedAuthenticatedCrc(freshPinia);

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: StudyCanvasView,
        },
      ],
    });
    await router.push("/studies/CADENCE-201?section=participants");
    await router.isReady();

    const launcherWrapper = mount(
      {
        components: { ConfirmationDialogHost },
        template: "<router-view /><ConfirmationDialogHost />",
      },
      { global: { plugins: [freshPinia, router] }, attachTo: document.body }
    );
    await flushPromises();
    await router.push({
      name: "study",
      params: { studyCode: "CADENCE-201" },
      query: {
        stage: "conduct",
        participant: `participant:${SITELESS_PARTICIPANT_ID}`,
        form: "new",
      },
    });
    await flushPromises();

    expect(getEnrollmentScheduleSpy).not.toHaveBeenCalled();
    expect(getSoaSpy).toHaveBeenCalledTimes(2);
    launcherWrapper.unmount();
  });
});
