import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, nextTick, reactive, ref } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { ApiError } from "../src/api/client";
import { ecrfFormsApi, type EcrfForm } from "../src/api/ecrfFormsApi";
import { ecrfQueriesApi } from "../src/api/ecrfQueriesApi";
import { executionApi } from "../src/api/executionApi";
import { kernelApi } from "../src/api/kernelApi";
import {
  clearKernelStudyCache,
  findEnrollmentScheduleOptions,
  findKernelEnrollmentRef,
} from "../src/canvas/kernelStudy";
import { fetchSubjectPeek } from "../src/canvas/peek/fetchSubjectPeek";
import CanvasFormWorkspace from "../src/components/canvas/CanvasFormWorkspace.vue";
import { useParticipantCasebook } from "../src/components/canvas/useParticipantCasebook";
import EcrfFormPanel from "../src/components/ecrf/EcrfFormPanel.vue";
import { useEcrfForm } from "../src/composables/useEcrfForm";
import {
  clearEntityPeekQueryCache,
  entityPeekQueryClient,
  useEntityPeekQuery,
} from "../src/composables/useEntityPeekQuery";
import {
  createScopeBoundRunner,
  runInActiveClinicalScope,
} from "../src/composables/useScopeBoundAsync";
import { useAuthStore } from "../src/stores/auth";
import { clearActiveStudyScope } from "../src/composables/useActiveStudyScope";
import { useClinicalScopeStore } from "../src/stores/clinicalScope";
import { useStudyCanvasStore } from "../src/stores/studyCanvas";
import { useToastStore } from "../src/stores/toasts.js";
import {
  activateWorkspaceScope,
  advanceWorkspaceScopeEpoch,
  getWorkspaceScopeEpoch,
  getWorkspaceScopeSignal,
  intersectWorkspaceScopeWithGrants,
  onWorkspaceScopeEpochChange,
  syncWorkspaceScope,
  useWorkspaceScopeEpochRef,
} from "../src/stores/workspaceScope";
import { scopedKey } from "../src/utils/userScopedStorage.js";
import EcrfView from "../src/views/EcrfView.vue";

interface Deferred<T> {
  promise: Promise<T>;
  resolve: (value: T) => void;
  reject: (reason?: unknown) => void;
}

function createDeferred<T>(): Deferred<T> {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function createTestRouter() {
  const Dummy = defineComponent({ render: () => h("div", "view") });
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: "/ecrf", name: "ecrf", component: Dummy },
      { path: "/studies/:studyCode", name: "study", component: Dummy },
    ],
  });
}

function makeForm(
  formId: string,
  enrollmentId: string,
  value: string,
  version = 1
): EcrfForm {
  return {
    form_id: formId,
    enrollment_id: enrollmentId,
    collection_spec_id: "spec-vitals",
    planned_activity_id: "visit-1",
    version,
    status: "open",
    content_hash: `hash-${formId}-v${version}`,
    can_record: true,
    collected_at: "2027-03-14T09:00:00Z",
    locks: [],
    signatures: [],
    assertions: [],
    items: [
      {
        item_id: "item-hr",
        label: "Heart Rate",
        data_type: "text",
        revision: version,
        value: { type: "text", value },
      },
    ],
  } as unknown as EcrfForm;
}

describe("WORK-FEAT-710: Composable Scope-Bound Async Guard & TanStack Query Epoch Integration", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    clearKernelStudyCache();
    clearEntityPeekQueryCache();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearKernelStudyCache();
    clearEntityPeekQueryCache();
  });

  describe("Scenario 1 — Authorized patient and visit selection with atomic rollback", () => {
    it("atomically switches patient and visit, strips stale visit/form query params, and rolls back on dirty-work cancel", async () => {
      const router = createTestRouter();
      await router.push(
        "/ecrf?studyId=STUDY-A&siteId=SITE-01&subjectId=SUBJ-A&visitId=VISIT-1&plannedActivityId=ACT-1&collectionSpecId=SPEC-1&formId=FORM-1"
      );
      await router.isReady();

      const scopeStore = useClinicalScopeStore();
      syncWorkspaceScope({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-A",
        visitId: "VISIT-1",
      });
      const epochBefore = getWorkspaceScopeEpoch();
      const epochRef = useWorkspaceScopeEpochRef();
      expect(epochRef.value).toBe(epochBefore);

      // Switch to Patient B and Visit 2
      const committed = await activateWorkspaceScope({
        subjectId: "SUBJ-B",
        visitId: "VISIT-2",
        router,
        route: router.currentRoute.value,
        syncRouteQuery: true,
      });

      expect(committed.committed).toBe(true);
      expect(committed.rolledBack).toBe(false);
      expect(scopeStore.activeSubjectId).toBe("SUBJ-B");
      expect(scopeStore.activeVisitId).toBe("VISIT-2");
      expect(epochRef.value).toBeGreaterThan(epochBefore);
      expect(router.currentRoute.value.query).toEqual({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-B",
        visitId: "VISIT-2",
      });

      // Switch to Patient C without explicit visit -> clears activeVisitId and strips visitId
      const committedNoVisit = await activateWorkspaceScope({
        subjectId: "SUBJ-C",
        router,
        route: router.currentRoute.value,
        syncRouteQuery: true,
      });
      expect(committedNoVisit.committed).toBe(true);
      expect(scopeStore.activeSubjectId).toBe("SUBJ-C");
      expect(scopeStore.activeVisitId).toBe("");
      expect(router.currentRoute.value.query.visitId).toBeUndefined();

      // Re-select Patient B + Visit 2, then cancel a transition to Patient A via dirty guard
      await activateWorkspaceScope({
        subjectId: "SUBJ-B",
        visitId: "VISIT-2",
        router,
        route: router.currentRoute.value,
        syncRouteQuery: true,
      });
      const removeGuard = router.beforeEach((to) => {
        if (to.query.subjectId === "SUBJ-A") return false;
      });
      const cancelled = await activateWorkspaceScope({
        subjectId: "SUBJ-A",
        visitId: "VISIT-9",
        router,
        route: router.currentRoute.value,
        syncRouteQuery: true,
      });
      removeGuard();

      expect(cancelled.committed).toBe(false);
      expect(cancelled.rolledBack).toBe(true);
      expect(scopeStore.activeSubjectId).toBe("SUBJ-B");
      expect(scopeStore.activeVisitId).toBe("VISIT-2");
      expect(router.currentRoute.value.query.subjectId).toBe("SUBJ-B");
      expect(router.currentRoute.value.query.visitId).toBe("VISIT-2");
    });

    it("advances workspaceScopeEpoch and notifies onWorkspaceScopeEpochChange when only visitId changes", () => {
      syncWorkspaceScope({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-A",
        visitId: "VISIT-1",
      });
      const listener = vi.fn();
      const unsub = onWorkspaceScopeEpochChange(listener);
      const before = getWorkspaceScopeEpoch();

      syncWorkspaceScope({ visitId: "VISIT-2" });

      expect(getWorkspaceScopeEpoch()).toBe(before + 1);
      expect(listener).toHaveBeenCalledTimes(1);
      unsub();
    });
  });

  describe("Scenario 2 — Delayed prior-patient responses contribute zero fields, cache, or callbacks", () => {
    it("runInActiveClinicalScope aborts superseded calls, runs beforeAwait eagerly, and drops late resolutions", async () => {
      const deferredA = createDeferred<string>();
      const signals: AbortSignal[] = [];
      let clearedBeforeAwait = false;
      const runner = createScopeBoundRunner();

      const runA = runner.run(
        {
          beforeAwait: () => {
            clearedBeforeAwait = true;
          },
        },
        async ({ signal }) => {
          signals.push(signal);
          return deferredA.promise;
        }
      );

      expect(clearedBeforeAwait).toBe(true);
      expect(signals[0].aborted).toBe(false);

      advanceWorkspaceScopeEpoch();
      expect(signals[0].aborted).toBe(true);

      deferredA.resolve("STALE-PATIENT-A");
      const resA = await runA;
      expect(resA.committed).toBe(false);
      expect(resA.aborted).toBe(true);
    });

    it("clinicalScope.loadSubjects eagerly clears prior study subjects, forwards AbortSignal, and discards delayed responses", async () => {
      const scopeStore = useClinicalScopeStore();
      scopeStore.activeStudyId = "STUDY-A";
      scopeStore.subjects = [
        {
          id: "SUBJ-A-OLD",
          status: "ACTIVE",
          active_protocol_version: "1.0",
          isGated: false,
        },
      ];
      scopeStore.subjectsTotal = 1;

      const deferredB = createDeferred<{
        items: Array<{
          id: string;
          subject_id: string;
          study_id: string;
          site_id: string | null;
          status: string;
          active_protocol_version: string;
          enrollment_index: number;
        }>;
        total: number;
        limit: number;
        offset: number;
      }>();
      const deferredC =
        createDeferred<
          typeof deferredB extends Deferred<infer U> ? U : never
        >();
      const capturedSignals: Array<AbortSignal | undefined> = [];

      vi.spyOn(executionApi, "listSubjects").mockImplementation(
        (query, opts) => {
          capturedSignals.push(opts?.signal);
          return query.studyId === "STUDY-B"
            ? deferredB.promise
            : deferredC.promise;
        }
      );

      const loadB = scopeStore.loadSubjects("STUDY-B");
      // Eagerly cleared before STUDY-B settles
      expect(scopeStore.subjects).toEqual([]);
      expect(scopeStore.subjectsTotal).toBe(0);

      // Rapid switch to STUDY-C
      const loadC = scopeStore.loadSubjects("STUDY-C");
      expect(capturedSignals[0]?.aborted).toBe(true);

      deferredC.resolve({
        items: [
          {
            id: "uuid-c1",
            subject_id: "SUBJ-C-001",
            study_id: "STUDY-C",
            site_id: "SITE-02",
            status: "ACTIVE",
            active_protocol_version: "2.0",
            enrollment_index: 1,
          },
        ],
        total: 1,
        limit: 200,
        offset: 0,
      });
      expect(await loadC).toBe(true);

      // Delayed STUDY-B response arrives late
      deferredB.resolve({
        items: [
          {
            id: "uuid-b1",
            subject_id: "SUBJ-B-STALE",
            study_id: "STUDY-B",
            site_id: "SITE-01",
            status: "ACTIVE",
            active_protocol_version: "1.0",
            enrollment_index: 1,
          },
        ],
        total: 1,
        limit: 200,
        offset: 0,
      });
      expect(await loadB).toBe(false);
      expect(scopeStore.subjects.map((s) => s.id)).toEqual(["SUBJ-C-001"]);
    });

    it("clinicalScope.loadSubjects clears prior study subjects when study switches via activateWorkspaceScope before loadSubjects", async () => {
      const scopeStore = useClinicalScopeStore();
      vi.spyOn(executionApi, "listSubjects").mockResolvedValueOnce({
        items: [
          {
            id: "uuid-a1",
            subject_id: "SUBJ-A-001",
            study_id: "STUDY-A",
            site_id: "SITE-01",
            status: "ACTIVE",
            active_protocol_version: "1.0",
            enrollment_index: 1,
          },
        ],
        total: 1,
        limit: 200,
        offset: 0,
      });

      expect(await scopeStore.loadSubjects("STUDY-A")).toBe(true);
      expect(scopeStore.subjects.map((s) => s.id)).toEqual(["SUBJ-A-001"]);
      expect(scopeStore.subjectsStudyId).toBe("STUDY-A");

      const activation = await activateWorkspaceScope({
        studyId: "STUDY-B",
        siteId: "",
        subjectId: "",
      });
      expect(activation.committed).toBe(true);
      expect(scopeStore.activeStudyId).toBe("STUDY-B");

      const deferredB = createDeferred<{
        items: Array<{
          id: string;
          subject_id: string;
          study_id: string;
          site_id: string | null;
          status: string;
          active_protocol_version: string;
          enrollment_index: number;
        }>;
        total: number;
        limit: number;
        offset: number;
      }>();
      vi.spyOn(executionApi, "listSubjects").mockReturnValueOnce(
        deferredB.promise
      );

      const loadB = scopeStore.loadSubjects("STUDY-B");
      // Must be cleared immediately even though activeStudyId was already STUDY-B
      expect(scopeStore.subjects).toEqual([]);
      expect(scopeStore.subjectsTotal).toBe(0);
      expect(scopeStore.subjectsStudyId).toBe("");

      deferredB.resolve({
        items: [
          {
            id: "uuid-b1",
            subject_id: "SUBJ-B-001",
            study_id: "STUDY-B",
            site_id: "SITE-02",
            status: "ACTIVE",
            active_protocol_version: "2.0",
            enrollment_index: 1,
          },
        ],
        total: 1,
        limit: 200,
        offset: 0,
      });
      expect(await loadB).toBe(true);
      expect(scopeStore.subjects.map((s) => s.id)).toEqual(["SUBJ-B-001"]);
      expect(scopeStore.subjectsStudyId).toBe("STUDY-B");
    });

    it("clinicalScope.loadSubjects resets subjectsLoading when aborted by a site or visit change via syncWorkspaceScope", async () => {
      const scopeStore = useClinicalScopeStore();
      syncWorkspaceScope({
        studyId: "STUDY-B",
        siteId: "SITE-01",
        visitId: "VISIT-1",
      });

      const deferredB = createDeferred<{
        items: Array<{
          id: string;
          subject_id: string;
          study_id: string;
          site_id: string | null;
          status: string;
          active_protocol_version: string;
          enrollment_index: number;
        }>;
        total: number;
        limit: number;
        offset: number;
      }>();
      let capturedSignal: AbortSignal | undefined;
      vi.spyOn(executionApi, "listSubjects").mockImplementationOnce(
        (_query, opts) => {
          capturedSignal = opts?.signal;
          return deferredB.promise;
        }
      );

      const loadB = scopeStore.loadSubjects("STUDY-B");
      expect(scopeStore.subjectsLoading).toBe(true);
      expect(capturedSignal?.aborted).toBe(false);

      // Site/visit change advances the epoch without changing the study
      syncWorkspaceScope({ siteId: "SITE-02", visitId: "VISIT-2" });
      expect(capturedSignal?.aborted).toBe(true);
      expect(scopeStore.subjectsLoading).toBe(false);

      deferredB.resolve({
        items: [
          {
            id: "uuid-b1",
            subject_id: "SUBJ-B-STALE",
            study_id: "STUDY-B",
            site_id: "SITE-01",
            status: "ACTIVE",
            active_protocol_version: "1.0",
            enrollment_index: 1,
          },
        ],
        total: 1,
        limit: 200,
        offset: 0,
      });
      expect(await loadB).toBe(false);
      expect(scopeStore.subjectsLoading).toBe(false);
      expect(scopeStore.subjects).toEqual([]);
      expect(scopeStore.subjectsStudyId).toBe("");
    });

    it("useParticipantCasebook eagerly clears forms on enrollment switch, aborts Patient A signal, and drops delayed Patient A forms", async () => {
      const deferredA =
        createDeferred<
          Array<{ form_id: string; collection_spec_id: string; status: string }>
        >();
      const deferredB =
        createDeferred<
          Array<{ form_id: string; collection_spec_id: string; status: string }>
        >();
      const signals: Array<AbortSignal | undefined> = [];

      vi.spyOn(ecrfFormsApi, "listForEnrollment").mockImplementation(
        (enrollmentId, opts) => {
          const sig = opts && "aborted" in opts ? opts : opts?.signal;
          signals.push(sig);
          return (
            enrollmentId === "enr-A" ? deferredA.promise : deferredB.promise
          ) as never;
        }
      );

      const props = reactive({
        studyCode: "STUDY-A",
        siteCode: "SITE-01",
        subjectCode: "SUBJ-A",
        enrollmentId: "enr-A" as string | null,
        schedule: null,
        formLocation: () => null,
      });
      const loadedCallbacks: string[][] = [];

      const Wrapper = defineComponent({
        setup() {
          const cb = useParticipantCasebook(props, (loaded) => {
            loadedCallbacks.push(loaded.map((f) => f.form_id));
          });
          return { cb };
        },
        render: () => h("div"),
      });

      const wrapper = mount(Wrapper);
      await nextTick();
      expect(signals).toHaveLength(1);
      expect(signals[0]?.aborted).toBe(false);

      // Switch to Patient B while Patient A is still in flight
      props.enrollmentId = "enr-B";
      props.subjectCode = "SUBJ-B";
      await nextTick();

      expect(signals[0]?.aborted).toBe(true);
      expect(wrapper.vm.cb.forms.value).toEqual([]);

      deferredB.resolve([
        { form_id: "form-B-1", collection_spec_id: "spec-1", status: "open" },
      ]);
      await flushPromises();
      expect(wrapper.vm.cb.forms.value.map((f) => f.form_id)).toEqual([
        "form-B-1",
      ]);

      // Delayed Patient A response arrives after Patient B is active
      deferredA.resolve([
        {
          form_id: "form-A-STALE",
          collection_spec_id: "spec-1",
          status: "open",
        },
      ]);
      await flushPromises();

      expect(wrapper.vm.cb.forms.value.map((f) => f.form_id)).toEqual([
        "form-B-1",
      ]);
      expect(loadedCallbacks).toEqual([["form-B-1"]]);
      wrapper.unmount();
    });

    it("studyCanvas.loadRecord eagerly clears prior enrollmentId, forwards AbortSignal, and discards delayed responses", async () => {
      const canvas = useStudyCanvasStore();
      canvas.openStudy("STUDY-A");

      const deferredA = createDeferred<{ enrollment_ref: string }>();
      const deferredB = createDeferred<{ enrollment_ref: string }>();
      const signals: Array<AbortSignal | undefined> = [];

      vi.spyOn(kernelApi, "lookupEnrollment").mockImplementation(
        (query, opts) => {
          signals.push(opts?.signal);
          return (
            query.subjectCode === "SUBJ-A"
              ? deferredA.promise
              : deferredB.promise
          ) as never;
        }
      );

      const loadA = canvas.loadRecord({
        id: "p-A",
        subject_id: "SUBJ-A",
        study_id: "STUDY-A",
        site_id: "SITE-01",
        status: "ACTIVE",
        active_protocol_version: "1.0",
        enrollment_index: 1,
      });

      // Switch to Patient B before Patient A settles
      const loadB = canvas.loadRecord({
        id: "p-B",
        subject_id: "SUBJ-B",
        study_id: "STUDY-A",
        site_id: "SITE-01",
        status: "ACTIVE",
        active_protocol_version: "1.0",
        enrollment_index: 2,
      });
      expect(signals[0]?.aborted).toBe(true);
      expect(canvas.record.subjectCode).toBe("SUBJ-B");
      expect(canvas.record.enrollmentId).toBeNull();

      deferredB.resolve({
        enrollment_ref: "enrollment:22222222-2222-2222-2222-222222222222@1",
      });
      expect(await loadB).toBe(true);
      expect(canvas.record.enrollmentId).toBe(
        "22222222-2222-2222-2222-222222222222"
      );

      // Delayed Patient A response arrives late
      deferredA.resolve({
        enrollment_ref: "enrollment:11111111-1111-1111-1111-111111111111@1",
      });
      expect(await loadA).toBe(false);
      expect(canvas.record.subjectCode).toBe("SUBJ-B");
      expect(canvas.record.enrollmentId).toBe(
        "22222222-2222-2222-2222-222222222222"
      );
    });

    it("useEcrfForm passes AbortSignal in loadInternal, eagerly clears prior form, and guards open/save/sign across epoch switches", async () => {
      const formA = makeForm("form-A", "enr-A", "72", 1);
      const formB = makeForm("form-B", "enr-B", "88", 1);
      const deferredLoadB = createDeferred<EcrfForm>();
      const capturedSignals: Array<AbortSignal | undefined> = [];

      vi.spyOn(ecrfFormsApi, "getForm").mockImplementation((id, opts) => {
        const sig = opts && "aborted" in opts ? opts : opts?.signal;
        capturedSignals.push(sig);
        if (id === "form-A") return Promise.resolve(formA);
        return deferredLoadB.promise;
      });

      const ecrf = useEcrfForm();
      await ecrf.load("form-A");
      expect(ecrf.form.value?.form_id).toBe("form-A");
      expect(capturedSignals[0]).toBeInstanceOf(AbortSignal);

      // Switching to form-B eagerly clears form-A before awaiting
      const loadBPending = ecrf.load("form-B");
      expect(ecrf.form.value).toBeNull();
      expect(Object.keys(ecrf.entries)).toEqual([]);

      deferredLoadB.resolve(formB);
      await loadBPending;
      expect(ecrf.form.value?.form_id).toBe("form-B");

      // Guard open() across epoch switch: delayed openForm must not call load()
      const deferredOpen = createDeferred<{ form_id: string }>();
      vi.spyOn(ecrfFormsApi, "openForm").mockReturnValue(
        deferredOpen.promise as never
      );
      const getFormCallsBeforeOpen = vi.mocked(ecrfFormsApi.getForm).mock.calls
        .length;

      const openPromise = ecrf.open({
        enrollmentId: "enr-B",
        collectionSpecId: "spec-vitals",
        plannedActivityId: "visit-1",
        collectedAt: "2026-12-14T10:00:00Z",
      });
      advanceWorkspaceScopeEpoch();
      deferredOpen.resolve({ form_id: "form-STALE-OPEN" });
      await openPromise;
      expect(vi.mocked(ecrfFormsApi.getForm).mock.calls.length).toBe(
        getFormCallsBeforeOpen
      );

      // Guard save() across epoch switch: delayed saveValues must not mutate outcome or reload
      ecrf.entries["item-hr"].text = "95";
      const deferredSave = createDeferred<{
        version: number;
        values: Array<{ changed: boolean }>;
      }>();
      vi.spyOn(ecrfFormsApi, "saveValues").mockReturnValue(
        deferredSave.promise as never
      );
      const savePromise = ecrf.save("Updated vitals reading");
      advanceWorkspaceScopeEpoch();
      deferredSave.resolve({ version: 2, values: [{ changed: true }] });
      await savePromise;
      expect(ecrf.outcome.value).toBeNull();

      // Guard sign() across epoch switch: delayed signForm must not mutate signOutcome or reload
      ecrf.entries["item-hr"].text = "88";
      const deferredSign = createDeferred<unknown>();
      vi.spyOn(ecrfFormsApi, "signForm").mockReturnValue(
        deferredSign.promise as never
      );
      const signPromise = ecrf.sign(
        "approved",
        "sig-token-1",
        "Verified values"
      );
      advanceWorkspaceScopeEpoch();
      deferredSign.resolve({ signature_id: "sig-1" });
      const signResult = await signPromise;
      expect(signResult).toBeNull();
      expect(ecrf.signOutcome.value).toBeNull();
    });

    it("useEcrfForm emits scope-independent toast notices when save fails (status null or 409) or sign completes after a scope switch", async () => {
      const scopeStore = useClinicalScopeStore();
      scopeStore.activeSubjectId = "SUBJ-001";
      const toastStore = useToastStore();
      toastStore.clear();

      const vitalsForm = {
        ...makeForm("form-vitals-1", "enr-1", "72", 1),
        collection_title: "Vitals",
      } as EcrfForm;
      vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(vitalsForm);

      const ecrf = useEcrfForm();
      await ecrf.load("form-vitals-1");

      // 1) Network drop (status === null) after scope switch -> uncertain save toast
      ecrf.entries["item-hr"].text = "75";
      const deferredNetErr = createDeferred<unknown>();
      vi.spyOn(ecrfFormsApi, "saveValues").mockReturnValueOnce(
        deferredNetErr.promise as never
      );
      const saveNetPromise = ecrf.save("Updated vitals reading");
      advanceWorkspaceScopeEpoch();
      deferredNetErr.reject(new ApiError("Network dropped", null, null));
      await saveNetPromise;

      expect(ecrf.outcome.value).toBeNull();
      expect(toastStore.toasts).toContainEqual(
        expect.objectContaining({
          tone: "error",
          title: "Save status for Vitals, SUBJ-001 is uncertain",
          timeoutMs: 0,
        })
      );

      // 2) 409 conflict after scope switch -> failed save toast
      toastStore.clear();
      ecrf.entries["item-hr"].text = "76";
      const deferred409 = createDeferred<unknown>();
      vi.spyOn(ecrfFormsApi, "saveValues").mockReturnValueOnce(
        deferred409.promise as never
      );
      const save409Promise = ecrf.save("Updated vitals reading again");
      advanceWorkspaceScopeEpoch();
      deferred409.reject(
        new ApiError("Revision stale", 409, "Conflict", {
          code: "K.Collection.RevisionStale",
        })
      );
      await save409Promise;

      expect(ecrf.outcome.value).toBeNull();
      expect(toastStore.toasts).toContainEqual(
        expect.objectContaining({
          tone: "error",
          title: "Save for Vitals, SUBJ-001 did not complete",
          timeoutMs: 0,
        })
      );

      // 3) Signature accepted after scope switch -> signed confirmation toast
      toastStore.clear();
      ecrf.entries["item-hr"].text = "72";
      const deferredSign = createDeferred<unknown>();
      const signSpy = vi
        .spyOn(ecrfFormsApi, "signForm")
        .mockReturnValueOnce(deferredSign.promise as never);
      const signPromise = ecrf.sign(
        "approved",
        "sig-token-2",
        "Verified vitals"
      );
      advanceWorkspaceScopeEpoch();
      deferredSign.resolve({ signature_id: "sig-2" });
      expect(await signPromise).toBeNull();
      expect(signSpy).toHaveBeenCalledTimes(1);
      expect(ecrf.signOutcome.value).toBeNull();
      expect(toastStore.toasts).toContainEqual(
        expect.objectContaining({
          tone: "success",
          title: "Signed Vitals, SUBJ-001",
        })
      );
    });

    it("useEntityPeekQuery keys by workspaceScopeEpoch, forwards TanStack Query signal, and cancels/purges cache on epoch change", async () => {
      const deferredNode = createDeferred<{
        ref: string;
        kind: string;
        code: string;
        title: string;
        status: string;
      }>();
      const capturedSignals: Array<AbortSignal | undefined> = [];

      vi.spyOn(kernelApi, "getNode").mockImplementation((_ref, opts) => {
        capturedSignals.push(opts?.signal);
        return deferredNode.promise as never;
      });
      vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([] as never);
      vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
        expected_visits: [],
      } as never);

      const nodeRef = ref("enrollment:11111111-2222-3333-4444-555555555555@1");
      const category = ref<"subject">("subject");
      const studyCode = ref("STUDY-A");
      const fallbackLabel = ref("SUBJ-A");
      const kindLabel = ref("Participant");
      const enabled = ref(true);

      const Wrapper = defineComponent({
        setup() {
          const query = useEntityPeekQuery({
            nodeRef,
            category,
            studyCode,
            fallbackLabel,
            kindLabel,
            enabled,
          });
          return { query };
        },
        render: () => h("div"),
      });

      const pinia = createPinia();
      setActivePinia(pinia);
      const epochBefore = getWorkspaceScopeEpoch(pinia);
      const wrapper = mount(Wrapper, { global: { plugins: [pinia] } });
      await nextTick();
      expect(capturedSignals.length).toBeGreaterThanOrEqual(1);
      const firstSignal = capturedSignals[0];
      expect(firstSignal).toBeInstanceOf(AbortSignal);
      expect(firstSignal?.aborted).toBe(false);

      // Disable and switch workspace scope epoch -> cancels in-flight query and purges prior-epoch cache
      enabled.value = false;
      await nextTick();
      advanceWorkspaceScopeEpoch(pinia);
      await flushPromises();

      expect(firstSignal?.aborted).toBe(true);
      expect(
        entityPeekQueryClient
          .getQueryCache()
          .getAll()
          .filter((q) => q.queryKey[1] === epochBefore)
      ).toHaveLength(0);
      expect(
        entityPeekQueryClient
          .getQueryCache()
          .getAll()
          .filter((q) => q.state.data !== undefined)
      ).toHaveLength(0);

      deferredNode.resolve({
        ref: nodeRef.value,
        kind: "enrollment",
        code: "SUBJ-A",
        title: "SUBJ-A",
        status: "ACTIVE",
      });
      await flushPromises();
      expect(wrapper.vm.query.data.value).toBeUndefined();
      expect(
        entityPeekQueryClient
          .getQueryCache()
          .getAll()
          .filter((q) => q.state.data !== undefined)
      ).toHaveLength(0);
      wrapper.unmount();
    });
  });

  describe("Scenario 3 — Scope or permission denied (fail closed)", () => {
    it("intersectWorkspaceScopeWithGrants unconditionally advances epoch, aborts broader-role requests, clears unauthorized activeVisitId, and purges peek cache", () => {
      const pinia = createPinia();
      setActivePinia(pinia);
      const scopeStore = useClinicalScopeStore(pinia);
      syncWorkspaceScope({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-A",
        visitId: "VISIT-1",
      });

      // Seed an entry in entityPeekQueryClient
      entityPeekQueryClient.setQueryData(["entity-peek", "stale"], {
        category: "subject",
      });
      expect(entityPeekQueryClient.getQueryCache().getAll().length).toBe(1);

      const epochBefore = getWorkspaceScopeEpoch(pinia);
      const signalBefore = getWorkspaceScopeSignal(pinia);
      expect(signalBefore.aborted).toBe(false);

      // Narrow persona to SITE-02 (unauthorized for SITE-01 / SUBJ-A)
      const intersected = intersectWorkspaceScopeWithGrants(
        {
          reason: "persona-switch",
          studyIds: ["STUDY-A"],
          siteIds: ["SITE-02"],
        },
        pinia
      );

      expect(getWorkspaceScopeEpoch(pinia)).toBeGreaterThan(epochBefore);
      expect(signalBefore.aborted).toBe(true);
      expect(intersected.siteId).toBe("");
      expect(intersected.subjectId).toBe("");
      expect(scopeStore.activeSubjectId).toBe("");
      expect(scopeStore.activeVisitId).toBe("");
      expect(entityPeekQueryClient.getQueryCache().getAll()).toHaveLength(0);
    });

    it.each([
      ["getNode", 403],
      ["getEnrollmentSchedule", 403],
      ["getSubjectDetail", 401],
      ["ecrfQueriesApi.listForStudy", 403],
    ] as const)(
      "fetchSubjectPeek fails closed to unauthorized with zero protected fields when %s rejects with %i",
      async (failingSource, statusCode) => {
        const subjectRef = "enrollment:11111111-2222-3333-4444-555555555555@1";
        const denied = new ApiError("Forbidden", statusCode, null);

        vi.spyOn(kernelApi, "getNode").mockImplementation(async () => {
          if (failingSource === "getNode") throw denied;
          return {
            ref: subjectRef,
            kind: "enrollment",
            code: "SUBJ-SECRET-001",
            title: "SUBJ-SECRET-001",
            status: "ACTIVE",
          } as never;
        });
        vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
          { ref: "study:s1@1", kind: "study", label: "STUDY-A" },
          { ref: "study_site:st1@1", kind: "study_site", label: "SITE-01" },
          { ref: subjectRef, kind: "enrollment", label: "SUBJ-SECRET-001" },
        ] as never);
        vi.spyOn(kernelApi, "getEnrollmentSchedule").mockImplementation(
          async () => {
            if (failingSource === "getEnrollmentSchedule") throw denied;
            return {
              enrollment_ref: subjectRef,
              expected_visits: [
                {
                  activity_id: "v-1",
                  name: "Secret Visit",
                  window_status: "Open",
                  target_date: "2026-05-08T14:30:00Z",
                },
              ],
            } as never;
          }
        );
        vi.spyOn(executionApi, "getSubjectDetail").mockImplementation(
          async () => {
            if (failingSource === "getSubjectDetail") throw denied;
            return {
              id: "id-1",
              subject_id: "SUBJ-SECRET-001",
              study_id: "STUDY-A",
              site_id: "SITE-01",
              status: "ACTIVE",
              active_protocol_version: "2.0",
              enrollment_index: 1,
              treatment_group: "ARM-SECRET",
              randomization_seed: "SEED-SECRET",
              investigational_product_id: "IP-SECRET",
            } as never;
          }
        );
        vi.spyOn(ecrfQueriesApi, "listForStudy").mockImplementation(
          async () => {
            if (failingSource === "ecrfQueriesApi.listForStudy") throw denied;
            return [
              {
                query_id: "q-1",
                status: "open",
                item_id: "item-1",
                messages: [{ text: "Secret discrepancy" }],
              },
            ] as never;
          }
        );
        vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([] as never);

        const peek = await fetchSubjectPeek(
          subjectRef,
          "STUDY-A",
          "SUBJ-SECRET-001"
        );

        expect(peek.accessState).toBe("unauthorized");
        expect(peek.visits).toEqual([]);
        expect(peek.attentionItems).toEqual([]);
        expect(peek.openQueryCount).toBe(0);
        expect(peek.siteCode).toBe("");
        expect(peek.protocolVersion).toBe("");
        expect(JSON.stringify(peek)).not.toContain("SUBJ-SECRET-001");
        expect(JSON.stringify(peek)).not.toContain("ARM-SECRET");
        expect(JSON.stringify(peek)).not.toContain("Secret Visit");
        expect(JSON.stringify(peek)).not.toContain("Secret discrepancy");
      }
    );

    it("useEcrfForm.loadInternal fails closed when loaded.enrollment_id mismatches the bound expectedEnrollmentId", async () => {
      const mismatchedForm = makeForm(
        "form-mismatched",
        "11111111-1111-1111-1111-111111111111",
        "SECRET-PATIENT-A-VALUE",
        1
      );
      vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(mismatchedForm);

      const expectedEnrollmentId = ref("22222222-2222-2222-2222-222222222222");
      const ecrf = useEcrfForm(undefined, { expectedEnrollmentId });

      await ecrf.load("form-mismatched");

      expect(ecrf.form.value).toBeNull();
      expect(Object.keys(ecrf.entries)).toEqual([]);
      expect(ecrf.loadError.value).toContain("does not belong");
    });

    it("runInActiveClinicalScope propagates 401/403 fail-closed when scope is still current", async () => {
      const forbidden = new ApiError("Forbidden", 403, null);
      await expect(
        runInActiveClinicalScope({}, async () => {
          throw forbidden;
        })
      ).rejects.toBe(forbidden);
    });
  });

  describe("PR #6574 verification follow-up regressions", () => {
    it("standalone eCRF participant switch advances scope epoch, aborts prior signal, and clears stale URL query params", async () => {
      vi.stubEnv("VITE_DEMO_MODE", "false");
      try {
        localStorage.clear();
        const pinia = createPinia();
        setActivePinia(pinia);
        const router = createRouter({
          history: createMemoryHistory(),
          routes: [
            {
              path: "/ecrf",
              name: "ecrf",
              component: defineComponent({ render: () => h("div") }),
            },
          ],
        });
        await router.push({
          path: "/ecrf",
          query: {
            studyId: "STUDY-A",
            siteId: "SITE-01",
            subjectId: "SUBJ-101-001",
            enrollmentId: "0192f3c4-0000-7000-8000-00000000e001",
            visitId: "VISIT-1",
            plannedActivityId: "ACT-1",
            collectionSpecId: "VS",
            formId: "0192f3c4-5e6a-7b8c-9d0e-00000000f001",
          },
        });
        await router.isReady();

        vi.spyOn(executionApi, "listSubjects").mockResolvedValue({
          items: [
            {
              id: "s-1",
              subject_id: "SUBJ-101-001",
              study_id: "STUDY-A",
              site_id: "SITE-01",
              status: "ENROLLED",
            },
            {
              id: "s-2",
              subject_id: "SUBJ-101-002",
              study_id: "STUDY-A",
              site_id: "SITE-01",
              status: "ENROLLED",
            },
          ],
          total: 2,
          limit: 200,
          offset: 0,
        } as never);
        vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(
          makeForm(
            "0192f3c4-5e6a-7b8c-9d0e-00000000f001",
            "0192f3c4-0000-7000-8000-00000000e001",
            "120",
            1
          ) as never
        );
        vi.spyOn(ecrfQueriesApi, "listForForm").mockResolvedValue([] as never);
        vi.spyOn(kernelApi, "lookupEnrollment").mockResolvedValue({
          enrollment_ref: "enrollment:0192f3c4-0000-7000-8000-00000000e002@1",
          study_ref: "study:s-a@1",
          study_site_ref: "study_site:st-1@1",
          site_code: "SITE-01",
          study_code: "STUDY-A",
        } as never);
        vi.spyOn(ecrfFormsApi, "listForEnrollment").mockResolvedValue(
          [] as never
        );
        vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
          expected_visits: [],
        } as never);

        const wrapper = mount(EcrfView, {
          global: {
            plugins: [pinia, router],
            mocks: { $t: (key: string) => key },
            stubs: { EcrfFormPanel: true },
          },
        });
        await flushPromises();

        const epochBefore = getWorkspaceScopeEpoch(pinia);
        const signalBefore = getWorkspaceScopeSignal(pinia);

        await wrapper.find("#ecrf-subject-selector").setValue("SUBJ-101-002");
        await flushPromises();

        expect(getWorkspaceScopeEpoch(pinia)).toBeGreaterThan(epochBefore);
        expect(signalBefore.aborted).toBe(true);
        expect(router.currentRoute.value.query.subjectId).toBe("SUBJ-101-002");
        expect(router.currentRoute.value.query.visitId).toBeUndefined();
        expect(
          router.currentRoute.value.query.plannedActivityId
        ).toBeUndefined();
        expect(
          router.currentRoute.value.query.collectionSpecId
        ).toBeUndefined();
        expect(router.currentRoute.value.query.formId).toBeUndefined();
        expect(router.currentRoute.value.query.enrollmentId).toBeUndefined();
        wrapper.unmount();
      } finally {
        vi.unstubAllEnvs();
      }
    });

    it("CanvasFormWorkspace and EcrfFormPanel enforce enrollmentContext.enrollmentId fail-closed guard", async () => {
      const pinia = createPinia();
      setActivePinia(pinia);
      const router = createTestRouter();
      await router.push("/studies/STUDY-A");
      await router.isReady();

      const mismatchedFormId = "0192f3c4-5e6a-7b8c-9d0e-00000000f099";
      const mismatchedForm = makeForm(
        mismatchedFormId,
        "11111111-1111-1111-1111-111111111111",
        "SECRET-VALUE",
        1
      );
      vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(
        mismatchedForm as never
      );
      vi.spyOn(ecrfQueriesApi, "listForForm").mockResolvedValue([] as never);

      // 1. CanvasFormWorkspace passes :enrollment-id and :enrollment-context to EcrfFormPanel
      const canvasWrapper = mount(CanvasFormWorkspace, {
        props: {
          studyCode: "STUDY-A",
          participant: {
            id: "sub-2",
            subject_id: "SUBJ-002",
            study_id: "STUDY-A",
            site_id: "SITE-01",
            status: "ENROLLED",
          } as never,
          enrollmentId: "22222222-2222-2222-2222-222222222222",
          formId: mismatchedFormId,
          canManageQueries: false,
          backLocation: "/studies/STUDY-A",
          backLabel: "Back",
          formLocation: () => "/studies/STUDY-A",
          observationLocation: () => "/studies/STUDY-A",
        },
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const panel = canvasWrapper.findComponent(EcrfFormPanel);
      expect(panel.props("enrollmentId")).toBe(
        "22222222-2222-2222-2222-222222222222"
      );
      expect(canvasWrapper.find('[data-testid="ecrf-form-id"]').exists()).toBe(
        false
      );
      expect(canvasWrapper.text()).toContain("does not belong");
      canvasWrapper.unmount();

      // 2. EcrfFormPanel with only enrollmentContext (no enrollmentId prop) also fails closed
      const panelWrapper = mount(EcrfFormPanel, {
        props: {
          formId: mismatchedFormId,
          enrollmentContext: {
            enrollmentId: "22222222-2222-2222-2222-222222222222",
            subjectCode: "SUBJ-002",
          },
        },
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      expect(panelWrapper.find('[data-testid="ecrf-form-id"]').exists()).toBe(
        false
      );
      expect(panelWrapper.text()).toContain("does not belong");
      panelWrapper.unmount();
    });

    it("findKernelEnrollmentRef and findEnrollmentScheduleOptions do not poison callers with a superseded caller's aborted promise", async () => {
      clearKernelStudyCache();

      const deferredLookup1 = createDeferred<unknown>();
      const deferredLookup2 = createDeferred<unknown>();
      let lookupCalls = 0;
      vi.spyOn(kernelApi, "lookupEnrollment").mockImplementation(
        (_params, opts) => {
          lookupCalls += 1;
          const deferred =
            lookupCalls === 1 ? deferredLookup1 : deferredLookup2;
          opts?.signal?.addEventListener("abort", () => {
            deferred.reject(new DOMException("Aborted", "AbortError"));
          });
          return deferred.promise as never;
        }
      );

      const c1 = new AbortController();
      const c2 = new AbortController();
      const firstLookup = findKernelEnrollmentRef(
        "STUDY-A",
        "SITE-01",
        "SUBJ-1",
        { signal: c1.signal }
      );
      c1.abort();
      const secondLookup = findKernelEnrollmentRef(
        "STUDY-A",
        "SITE-01",
        "SUBJ-1",
        { signal: c2.signal }
      );

      deferredLookup2.resolve({
        enrollment_ref: "enrollment:0192f3c4-0000-7000-8000-00000000e111@1",
        study_ref: "study:s-a@1",
        study_site_ref: "study_site:st-1@1",
        site_code: "SITE-01",
        study_code: "STUDY-A",
      });

      await expect(firstLookup).rejects.toMatchObject({ name: "AbortError" });
      await expect(secondLookup).resolves.toMatchObject({
        kind: "enrollment",
        id: "0192f3c4-0000-7000-8000-00000000e111",
      });

      const deferredSched1 = createDeferred<unknown>();
      const deferredSched2 = createDeferred<unknown>();
      let schedCalls = 0;
      vi.spyOn(kernelApi, "getEnrollmentSchedule").mockImplementation(
        (_ref, opts) => {
          schedCalls += 1;
          const deferred = schedCalls === 1 ? deferredSched1 : deferredSched2;
          opts?.signal?.addEventListener("abort", () => {
            deferred.reject(new DOMException("Aborted", "AbortError"));
          });
          return deferred.promise as never;
        }
      );

      const s1 = new AbortController();
      const s2 = new AbortController();
      const firstSched = findEnrollmentScheduleOptions(
        "0192f3c4-0000-7000-8000-00000000e111",
        { signal: s1.signal }
      );
      s1.abort();
      const secondSched = findEnrollmentScheduleOptions(
        "0192f3c4-0000-7000-8000-00000000e111",
        { signal: s2.signal }
      );

      deferredSched2.resolve({
        governance_status: "Governed",
        schedule: { activities: [], collection_specs: [] },
        expected_visits: [],
        site_code: "SITE-01",
      });

      await expect(firstSched).resolves.toBeNull();
      const resolvedSched = await secondSched;
      expect(resolvedSched).not.toBeNull();
      expect(resolvedSched?.siteCode).toBe("SITE-01");
    });

    it("syncWorkspaceScope preserves valid deep-linked visit/form/enrollment params when hydrating an initially empty store", async () => {
      localStorage.clear();
      clearActiveStudyScope();
      const pinia = createPinia();
      setActivePinia(pinia);
      const router = createTestRouter();
      await router.push({
        path: "/ecrf",
        query: {
          studyId: "STUDY-A",
          siteId: "SITE-01",
          subjectId: "SUBJ-1",
          visitId: "VISIT-1",
          plannedActivityId: "ACT-1",
          collectionSpecId: "VS",
          formId: "form-deep-1",
          enrollmentId: "enr-deep-1",
        },
      });
      await router.isReady();

      const scopeStore = useClinicalScopeStore(pinia);
      scopeStore.activeStudyId = "";
      scopeStore.activeSiteId = "";
      scopeStore.activeSubjectId = "";
      scopeStore.activeVisitId = "";

      syncWorkspaceScope({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-1",
        visitId: "VISIT-1",
        router,
        route: router.currentRoute.value,
        syncRouteQuery: true,
      });
      await flushPromises();

      expect(router.currentRoute.value.query).toMatchObject({
        studyId: "STUDY-A",
        siteId: "SITE-01",
        subjectId: "SUBJ-1",
        visitId: "VISIT-1",
        plannedActivityId: "ACT-1",
        collectionSpecId: "VS",
        formId: "form-deep-1",
        enrollmentId: "enr-deep-1",
      });
    });

    it("stale useEcrfForm.save removes only Form A's draft key without cancelling Form B's active draft timer", async () => {
      vi.useFakeTimers();
      try {
        localStorage.clear();
        const pinia = createPinia();
        setActivePinia(pinia);
        const authStore = useAuthStore(pinia);
        authStore.$patch({
          isAuthenticated: true,
          user: { id: "crc-1", tenantId: "tenant-1", username: "crc-1" },
        } as never);

        const formA = makeForm("form-a", "enr-a", "120", 1);
        const formB = makeForm("form-b", "enr-b", "110", 1);
        vi.spyOn(ecrfFormsApi, "getForm").mockImplementation(async (id) =>
          id === "form-a" ? formA : formB
        );
        const deferredSaveA = createDeferred<unknown>();
        vi.spyOn(ecrfFormsApi, "saveValues").mockReturnValue(
          deferredSaveA.promise as never
        );

        const ecrf = useEcrfForm();
        await ecrf.load("form-a");
        ecrf.entries["item-hr"].text = "125";
        await nextTick();
        vi.advanceTimersByTime(600);

        const keyA = scopedKey(
          { tenantId: "tenant-1", userId: "crc-1" },
          "ecrf_form_draft",
          "form-a"
        );
        const keyB = scopedKey(
          { tenantId: "tenant-1", userId: "crc-1" },
          "ecrf_form_draft",
          "form-b"
        );
        expect(keyA && localStorage.getItem(keyA)).toBeTruthy();

        const savePromise = ecrf.save("Updated systolic reading");
        advanceWorkspaceScopeEpoch(pinia);
        await ecrf.load("form-b");
        await nextTick();
        ecrf.entries["item-hr"].text = "132";
        await nextTick();

        // Form A's save resolves while Form B's debounced draft timer is still pending
        deferredSaveA.resolve({
          form_id: "form-a",
          version: 2,
          values: [{ item_id: "item-hr", changed: true }],
        });
        await savePromise;

        // Form A's storage key was cleaned up, while Form B's draft timer still fires and persists
        expect(keyA ? localStorage.getItem(keyA) : null).toBeNull();
        vi.advanceTimersByTime(600);
        expect(keyB && localStorage.getItem(keyB)).toContain("132");
      } finally {
        vi.useRealTimers();
      }
    });

    it("fetchSubjectPeek rejects with AbortError and skips supplemental fetches when aborted", async () => {
      const subjectRef = "enrollment:11111111-2222-3333-4444-555555555555@1";
      const detailSpy = vi
        .spyOn(executionApi, "getSubjectDetail")
        .mockResolvedValue(null as never);
      const queriesSpy = vi
        .spyOn(ecrfQueriesApi, "listForStudy")
        .mockResolvedValue([] as never);
      const sitesSpy = vi
        .spyOn(kernelApi, "listStudySites")
        .mockResolvedValue([] as never);

      // 1. Aborted during primary fetches -> never calls supplemental fetches
      const ac1 = new AbortController();
      vi.spyOn(kernelApi, "getNode").mockImplementation(async () => {
        ac1.abort();
        throw new DOMException("Aborted", "AbortError");
      });
      vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([] as never);
      vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
        expected_visits: [],
      } as never);

      await expect(
        fetchSubjectPeek(subjectRef, "STUDY-A", "SUBJ-A", ac1.signal)
      ).rejects.toMatchObject({ name: "AbortError" });
      expect(detailSpy).not.toHaveBeenCalled();
      expect(queriesSpy).not.toHaveBeenCalled();
      expect(sitesSpy).not.toHaveBeenCalled();

      // 2. Aborted during supplemental fetches -> rejects with AbortError instead of returning partial data
      const ac2 = new AbortController();
      vi.spyOn(kernelApi, "getNode").mockResolvedValue({
        ref: subjectRef,
        kind: "enrollment",
        code: "SUBJ-A",
        title: "SUBJ-A",
        status: "ACTIVE",
      } as never);
      detailSpy.mockImplementationOnce(async () => {
        ac2.abort();
        throw new DOMException("Aborted", "AbortError");
      });

      await expect(
        fetchSubjectPeek(subjectRef, "STUDY-A", "SUBJ-A", ac2.signal)
      ).rejects.toMatchObject({ name: "AbortError" });
    });
  });
});
