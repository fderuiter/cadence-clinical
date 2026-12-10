import { describe, it, expect, vi, beforeEach } from "vitest";
import { defineComponent, h } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import {
  createMemoryHistory,
  createRouter,
  NavigationFailureType,
} from "vue-router";
import {
  activateWorkspaceScope,
  advanceWorkspaceScopeEpoch,
  getWorkspaceScopeEpoch,
  getWorkspaceScopeSignal,
  syncWorkspaceScope,
} from "../../src/stores/workspaceScope";
import { useClinicalScopeStore } from "../../src/stores/clinicalScope";
import { useStudyCanvasStore } from "../../src/stores/studyCanvas";
import { useEtmfStore } from "../../src/stores/etmf";
import { ecrfFormsApi, type EcrfForm } from "../../src/api/ecrfFormsApi";
import { useEcrfForm } from "../../src/composables/useEcrfForm";

function createTestRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        path: "/studies/:studyCode",
        name: "study",
        component: { template: "<div />" },
      },
      {
        path: "/ecrf",
        name: "ecrf",
        component: { template: "<div />" },
      },
    ],
  });
}

describe("WORK-FEAT-707 / WORK-ADR-701: Atomic workspace scope activation, rollback & stale-response cancellation", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  it("commits synchronized stores and route query atomically when navigation succeeds", async () => {
    const router = createTestRouter();
    await router.push("/ecrf?studyId=STUDY-A&siteId=SITE-01");
    await router.isReady();

    const scopeStore = useClinicalScopeStore();
    const canvasStore = useStudyCanvasStore();
    const etmfStore = useEtmfStore();

    syncWorkspaceScope({ studyId: "STUDY-A", siteId: "SITE-01" });
    const initialEpoch = getWorkspaceScopeEpoch();

    const result = await activateWorkspaceScope({
      studyId: "STUDY-B",
      siteId: "SITE-02",
      router,
      route: router.currentRoute.value,
      syncRouteQuery: true,
    });

    expect(result.committed).toBe(true);
    expect(result.rolledBack).toBe(false);
    expect(result.epoch).toBeGreaterThan(initialEpoch);
    expect(scopeStore.activeStudyId).toBe("STUDY-B");
    expect(scopeStore.activeSiteId).toBe("SITE-02");
    expect(canvasStore.studyCode).toBe("STUDY-B");
    expect(etmfStore.currentStudyId).toBe("STUDY-B");
    expect(etmfStore.currentSiteId).toBe("SITE-02");
    expect(router.currentRoute.value.query).toMatchObject({
      studyId: "STUDY-B",
      siteId: "SITE-02",
    });
  });

  it("rolls back all synchronized stores atomically when a navigation guard cancels the scope transition", async () => {
    const router = createTestRouter();
    await router.push("/ecrf?studyId=STUDY-A&siteId=SITE-01");
    await router.isReady();

    const scopeStore = useClinicalScopeStore();
    const canvasStore = useStudyCanvasStore();
    const etmfStore = useEtmfStore();

    syncWorkspaceScope({ studyId: "STUDY-A", siteId: "SITE-01" });

    // Simulate dirty-branch guard rejecting the route update
    const removeGuard = router.beforeEach((to) => {
      if (to.query.studyId === "STUDY-B") {
        return false;
      }
    });

    const result = await activateWorkspaceScope({
      studyId: "STUDY-B",
      siteId: "SITE-02",
      router,
      route: router.currentRoute.value,
      syncRouteQuery: true,
    });

    removeGuard();

    expect(result.committed).toBe(false);
    expect(result.rolledBack).toBe(true);
    expect(scopeStore.activeStudyId).toBe("STUDY-A");
    expect(scopeStore.activeSiteId).toBe("SITE-01");
    expect(canvasStore.studyCode).toBe("STUDY-A");
    expect(etmfStore.currentStudyId).toBe("STUDY-A");
    expect(etmfStore.currentSiteId).toBe("SITE-01");
    expect(router.currentRoute.value.query).toMatchObject({
      studyId: "STUDY-A",
      siteId: "SITE-01",
    });
  });

  it("rolls back atomically if router.replace returns a cancelled NavigationFailure or rejects", async () => {
    const router = createTestRouter();
    await router.push("/ecrf?studyId=STUDY-A&siteId=SITE-01");
    await router.isReady();

    const scopeStore = useClinicalScopeStore();
    const canvasStore = useStudyCanvasStore();
    syncWorkspaceScope({ studyId: "STUDY-A", siteId: "SITE-01" });

    vi.spyOn(router, "replace").mockResolvedValueOnce({
      type: NavigationFailureType.aborted,
      from: router.currentRoute.value,
      to: router.currentRoute.value,
    } as never);

    const res1 = await activateWorkspaceScope({
      studyId: "STUDY-C",
      siteId: "SITE-09",
      router,
      route: router.currentRoute.value,
      syncRouteQuery: true,
    });
    expect(res1.committed).toBe(false);
    expect(res1.rolledBack).toBe(true);
    expect(scopeStore.activeStudyId).toBe("STUDY-A");
    expect(canvasStore.studyCode).toBe("STUDY-A");

    vi.spyOn(router, "replace").mockRejectedValueOnce(
      new Error("Router failed")
    );
    const res2 = await activateWorkspaceScope({
      studyId: "STUDY-D",
      siteId: "SITE-10",
      router,
      route: router.currentRoute.value,
      syncRouteQuery: true,
    });
    expect(res2.committed).toBe(false);
    expect(res2.rolledBack).toBe(true);
    expect(scopeStore.activeStudyId).toBe("STUDY-A");
  });

  it("advances monotonic scopeEpoch, aborts superseded AbortSignal, and discards delayed stale eCRF responses", async () => {
    syncWorkspaceScope({ studyId: "STUDY-A", siteId: "SITE-01" });
    const epoch1 = getWorkspaceScopeEpoch();
    const signal1 = getWorkspaceScopeSignal();
    expect(signal1.aborted).toBe(false);

    let resolveStaleForm!: (value: EcrfForm) => void;
    const stalePromise = new Promise<EcrfForm>((resolve) => {
      resolveStaleForm = resolve;
    });

    vi.spyOn(ecrfFormsApi, "getForm").mockReturnValueOnce(stalePromise);

    let composable!: ReturnType<typeof useEcrfForm>;
    const Harness = defineComponent({
      setup() {
        composable = useEcrfForm();
        return () => h("div");
      },
    });
    const wrapper = mount(Harness);

    // Kick off load in epoch 1
    const loadPromise = composable.load("01950000-0000-7000-8000-000000000707");

    // Rapid scope switch advances epoch & aborts signal1
    const { epoch: epoch2, signal: signal2 } = advanceWorkspaceScopeEpoch();
    expect(epoch2).toBeGreaterThan(epoch1);
    expect(signal1.aborted).toBe(true);
    expect(signal2.aborted).toBe(false);

    // Delayed response from epoch 1 resolves AFTER epoch 2 is active
    resolveStaleForm({
      form_id: "01950000-0000-7000-8000-000000000707",
      enrollment_id: "ENR-1",
      collection_spec_id: "VS",
      collection_title: "Stale Vital Signs",
      planned_activity_id: "ACT-1",
      status: "InProgress",
      version: 1,
      items: [],
    } as unknown as EcrfForm);

    await loadPromise;
    await flushPromises();

    // Stale response must NOT overwrite active scope state
    expect(composable.form.value).toBeNull();
    expect(composable.loading.value).toBe(false);

    wrapper.unmount();
  });
});
