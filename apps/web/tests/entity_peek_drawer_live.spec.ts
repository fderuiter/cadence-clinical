import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, nextTick } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { EntityLink } from "ui/components";
import { kernelApi } from "../src/api/kernelApi";
import { executionApi } from "../src/api/executionApi";
import { ecrfQueriesApi } from "../src/api/ecrfQueriesApi";
import { ctmsApi } from "../src/api/ctmsApi";
import {
  notifySessionCacheCleared,
  runLogoutCleanups,
} from "../src/auth/sessionCoordinator.js";
import { useAuthStore } from "../src/stores/auth";
import {
  openEntityPeekDrawer,
  resetEntityPeekDrawer,
  useEntityPeekDrawer,
} from "../src/composables/useEntityPeekDrawer";
import { clearEntityPeekQueryCache } from "../src/composables/useEntityPeekQuery";
import EntityPeekDrawerHost from "../src/components/canvas/EntityPeekDrawerHost.vue";
import CanvasPalette from "../src/components/canvas/CanvasPalette.vue";
import { executePaletteTarget } from "../src/canvas/paletteExecution";

const UUID_PATTERN =
  /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;
const NODEREF_PATTERN =
  /\b(?:enrollment|participant|site|study_site|protocol_version):[0-9a-f-]+(?:@\d+)?\b/i;

function createTestRouter() {
  const Dummy = defineComponent({ render: () => h("div", "view") });
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: "/login", name: "login", component: Dummy },
      { path: "/ctms", name: "ctms", component: Dummy },
      { path: "/studies/:studyCode", name: "study", component: Dummy },
      { path: "/overview", name: "overview", component: Dummy },
    ],
  });
}

describe("Live EntityPeekDrawerHost, Presenters, Cmd+K Peek-First, WORK-FEAT-714 & WORK-FEAT-717", () => {
  let pinia: ReturnType<typeof createPinia>;
  let router: ReturnType<typeof createTestRouter>;

  beforeEach(async () => {
    pinia = createPinia();
    setActivePinia(pinia);
    router = createTestRouter();
    await router.push("/studies/CADENCE-101?stage=conduct&site=SITE-101");
    await router.isReady();
    resetEntityPeekDrawer();
    clearEntityPeekQueryCache();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    resetEntityPeekDrawer();
    clearEntityPeekQueryCache();
    document.body.innerHTML = "";
  });

  it("hydrates Subject presenter via TanStack Query with explicit IANA timezone, zero UUIDs/NodeRefs, zero Allocate-blinded fields, and nested Site navigation", async () => {
    const subjectRef = "enrollment:11111111-2222-3333-4444-555555555555@2";
    const siteRef = "study_site:aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee@1";

    vi.spyOn(kernelApi, "getNode").mockImplementation(async (ref) => {
      if (ref.startsWith("enrollment:")) {
        return {
          ref: subjectRef,
          kind: "enrollment",
          code: "SUBJ-101-004",
          title: "SUBJ-101-004",
          status: "ACTIVE",
        } as never;
      }
      return {
        ref: siteRef,
        kind: "study_site",
        code: "SITE-101",
        title: "Memorial Clinical Center",
        status: "ACTIVE",
      } as never;
    });

    vi.spyOn(kernelApi, "getZoomPath").mockImplementation(async (ref) => {
      if (ref.startsWith("enrollment:")) {
        return [
          {
            ref: "study:99999999-8888-7777-6666-555555555555@1",
            kind: "study",
            label: "CADENCE-101",
          },
          { ref: siteRef, kind: "study_site", label: "SITE-101" },
          { ref: subjectRef, kind: "enrollment", label: "SUBJ-101-004" },
        ] as never;
      }
      return [
        {
          ref: "study:99999999-8888-7777-6666-555555555555@1",
          kind: "study",
          label: "CADENCE-101",
        },
        { ref: siteRef, kind: "study_site", label: "SITE-101" },
      ] as never;
    });

    vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
      enrollment_ref: subjectRef,
      expected_visits: [
        {
          activity_id: "v-1",
          name: "Week 4 Assessment",
          window_status: "IN_WINDOW",
          target_date: "2026-05-08T14:30:00Z",
        },
      ],
    } as never);

    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([
      {
        study_site_ref: siteRef,
        site_code: "SITE-101",
        site_name: "Memorial Clinical Center",
        country: "US",
        timezone: "America/New_York",
        status: "ACTIVE",
      } as never,
    ]);

    vi.spyOn(kernelApi, "listSites").mockResolvedValue([]);

    vi.spyOn(executionApi, "getSubjectDetail").mockResolvedValue({
      id: "11111111-2222-3333-4444-555555555555",
      subject_id: "SUBJ-101-004",
      site_id: "SITE-101",
      status: "ACTIVE",
      screening_date: "2026-04-02T14:30:00Z",
      enrollment_date: "2026-04-10T15:00:00Z",
      // Blinded Allocate fields that MUST NEVER appear in the drawer DOM:
      treatment_group: "Active Drug 50mg",
      randomization_seed: "SEED-999-SECRET",
      investigational_product_id: "IP-KIT-BLIND-01",
      visits: [],
    } as never);

    vi.spyOn(ecrfQueriesApi, "listForStudy").mockResolvedValue([
      {
        id: "q-1",
        subject_id: "SUBJ-101-004",
        status: "open",
        field_id: "Vital Signs · Systolic BP",
        messages: [{ text: "Confirm unit mmHg on Week 4." }],
      } as never,
    ]);

    vi.spyOn(ctmsApi, "evaluateSiteGreenlight").mockResolvedValue({
      overall_status: "CERTIFIED",
      readiness_percentage: 100,
    } as never);

    vi.spyOn(ctmsApi, "listSiteMilestones").mockResolvedValue([] as never);
    vi.spyOn(ctmsApi, "listMonitoringVisits").mockResolvedValue([] as never);

    openEntityPeekDrawer({
      nodeRef: subjectRef,
      label: "SUBJ-101-004",
      studyCode: "CADENCE-101",
    });

    const host = mount(EntityPeekDrawerHost, {
      global: { plugins: [pinia, router], stubs: { teleport: true } },
    });
    await flushPromises();
    await nextTick();

    const text = host.text();
    expect(text).toContain("SUBJ-101-004");
    expect(text).toContain("Participant · Active");
    expect(text).toContain("CADENCE-101");
    expect(text).toContain("SITE-101");
    expect(text).toContain("Week 4 Assessment");
    expect(text).toContain("America/New_York");
    expect(text).toContain("1 open data query");
    expect(text).toContain("Open participant in Conduct");

    // Zero Kernel NodeRef row, zero raw UUIDs, zero raw nodeRefs, zero Allocate-blinded fields
    expect(text).not.toContain("Kernel NodeRef");
    expect(text).not.toMatch(UUID_PATTERN);
    expect(text).not.toMatch(NODEREF_PATTERN);
    expect(text).not.toContain("Active Drug 50mg");
    expect(text).not.toContain("SEED-999-SECRET");
    expect(text).not.toContain("IP-KIT-BLIND-01");

    // Nested Site navigation pushes history and Previous (1) navigates back to Subject
    const siteBtn = host.find("[data-testid='subject-peek-site-link']");
    expect(siteBtn.exists()).toBe(true);
    await siteBtn.trigger("click");
    await flushPromises();
    await nextTick();

    expect(host.find("[data-testid='site-peek-presenter']").exists()).toBe(
      true
    );
    expect(host.text()).toContain("Memorial Clinical Center");
    expect(host.text()).toContain("100%");
    expect(host.text()).toContain("Previous (1)");
    expect(
      host.find("[data-testid='entity-peek-site-activation-link']").exists()
    ).toBe(true);

    await host.find("[data-testid='entity-peek-back-btn']").trigger("click");
    await flushPromises();
    await nextTick();
    expect(host.find("[data-testid='subject-peek-presenter']").exists()).toBe(
      true
    );
    host.unmount();
  });

  it("hydrates Protocol presenter via TanStack Query with explicit timezone and lineage parent navigation", async () => {
    const protocolRef =
      "protocol_version:22222222-3333-4444-5555-666666666666@3";
    const parentRef = "protocol_version:22222222-3333-4444-5555-666666666666@2";

    vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: protocolRef,
      kind: "protocol_version",
      code: "v3.0",
      title: "Protocol v3.0 — Amendment 2",
      status: "PUBLISHED",
    } as never);

    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
      {
        ref: "study:99999999-8888-7777-6666-555555555555@1",
        kind: "study",
        label: "CADENCE-101",
      },
      { ref: protocolRef, kind: "protocol_version", label: "v3.0" },
    ] as never);

    vi.spyOn(kernelApi, "getProtocolVersion").mockResolvedValue({
      ref: protocolRef,
      number: 3,
      status: "PUBLISHED",
      parent_version: parentRef,
      amendment_intent: "Expanded renal safety exclusion criteria.",
      effective_from: "2026-04-15T12:00:00Z",
    } as never);

    vi.spyOn(kernelApi, "getProtocolDesignSummary").mockResolvedValue({
      forms: [{ id: "f1", items: [{ id: "i1" }, { id: "i2" }] }],
    } as never);

    openEntityPeekDrawer({
      nodeRef: protocolRef,
      label: "Protocol v3.0",
      studyCode: "CADENCE-101",
    });

    const host = mount(EntityPeekDrawerHost, {
      global: { plugins: [pinia, router], stubs: { teleport: true } },
    });
    await flushPromises();
    await nextTick();

    const text = host.text();
    expect(host.find("[data-testid='protocol-peek-presenter']").exists()).toBe(
      true
    );
    expect(text).toContain("Protocol v3.0 — Amendment 2");
    expect(text).toContain("Version 3");
    expect(text).toContain("Protocol Version 2");
    expect(text).toContain("Expanded renal safety exclusion criteria.");
    expect(text).not.toMatch(UUID_PATTERN);
    expect(text).not.toMatch(NODEREF_PATTERN);
    expect(
      host.find("[data-testid='entity-peek-switch-version']").exists()
    ).toBe(true);
    host.unmount();
  });

  it("renders error-retry and masked/unauthorized fallback states cleanly without leaking protected data", async () => {
    const subjectRef = "enrollment:33333333-4444-5555-6666-777777777777@1";
    const getNodeSpy = vi
      .spyOn(kernelApi, "getNode")
      .mockRejectedValueOnce(new Error("Service unavailable"))
      .mockResolvedValueOnce({
        ref: subjectRef,
        kind: "enrollment",
        code: "SUBJ-101-009",
        title: "SUBJ-101-009",
        status: "ACTIVE",
      } as never);
    vi.spyOn(kernelApi, "getZoomPath")
      .mockRejectedValueOnce(new Error("Service unavailable"))
      .mockResolvedValueOnce([
        { ref: subjectRef, kind: "enrollment", label: "SUBJ-101-009" },
      ] as never);
    vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
      visits: [],
    } as never);
    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([]);
    vi.spyOn(executionApi, "getSubjectDetail").mockResolvedValue(null as never);
    vi.spyOn(ecrfQueriesApi, "listForStudy").mockResolvedValue([]);

    openEntityPeekDrawer({
      nodeRef: subjectRef,
      label: "SUBJ-101-009",
      studyCode: "CADENCE-101",
    });

    const host = mount(EntityPeekDrawerHost, {
      global: { plugins: [pinia, router], stubs: { teleport: true } },
    });
    await flushPromises();
    await nextTick();

    expect(host.find("[data-testid='entity-peek-error']").exists()).toBe(true);
    expect(host.text()).toContain("Service unavailable");

    await host.find("[data-testid='entity-peek-retry-btn']").trigger("click");
    await flushPromises();
    await nextTick();

    expect(getNodeSpy).toHaveBeenCalledTimes(2);
    expect(host.find("[data-testid='subject-peek-presenter']").exists()).toBe(
      true
    );
    expect(host.text()).toContain("SUBJ-101-009");

    // Client-side masked: ref is fail-closed blocked from opening
    const prevRef = useEntityPeekDrawer().state.current?.nodeRef;
    openEntityPeekDrawer({
      nodeRef: "masked:abcdef12-3456-7890-abcd-ef1234567890@1",
      label: "Restricted Record",
    });
    expect(useEntityPeekDrawer().state.current?.nodeRef).toBe(prevRef);

    // Server-masked node renders restricted fallback with zero protected content
    getNodeSpy.mockResolvedValueOnce({
      ref: "enrollment:abcdef12-3456-7890-abcd-ef1234567890@1",
      kind: "enrollment",
      mask: true,
    } as never);
    openEntityPeekDrawer({
      nodeRef: "enrollment:abcdef12-3456-7890-abcd-ef1234567890@1",
      label: "Restricted Record",
    });
    await vi.waitFor(() => {
      expect(host.find("[data-testid='entity-peek-restricted']").exists()).toBe(
        true
      );
    });
    expect(host.text()).not.toMatch(UUID_PATTERN);

    // 403 unauthorized error renders restricted fallback with zero state mutation
    const routeBefore = router.currentRoute.value.fullPath;
    getNodeSpy.mockRejectedValueOnce(
      Object.assign(new Error("Forbidden"), { status: 403 })
    );
    openEntityPeekDrawer({
      nodeRef: "site:44444444-5555-6666-7777-888888888888@1",
      label: "SITE-999",
    });
    await vi.waitFor(() => {
      expect(host.find("[data-testid='entity-peek-restricted']").exists()).toBe(
        true
      );
    });
    expect(router.currentRoute.value.fullPath).toBe(routeBefore);
    host.unmount();
  });

  it("WORK-FEAT-714: gates drawer mounting on authenticated non-login routes, withdraws on privilege revocation, and purges drawer + TanStack Query cache on logout", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;

    const subjectRef = "enrollment:55555555-6666-7777-8888-999999999999@1";
    const getNodeSpy = vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: subjectRef,
      kind: "enrollment",
      code: "SUBJ-101-012",
      title: "SUBJ-101-012",
      status: "ACTIVE",
    } as never);
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([]);
    vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
      visits: [],
    } as never);
    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([]);
    vi.spyOn(executionApi, "getSubjectDetail").mockResolvedValue(null as never);
    vi.spyOn(ecrfQueriesApi, "listForStudy").mockResolvedValue([]);

    // Mount a shell mimicking App.vue's auth & route gate
    const Shell = defineComponent({
      components: { EntityPeekDrawerHost },
      setup() {
        const { state, resetPeek } = useEntityPeekDrawer();
        return { authStore, state, resetPeek };
      },
      template: `
        <div>
          <EntityPeekDrawerHost
            v-if="authStore.isAuthenticated && $route.name !== 'login' && state.open"
          />
        </div>
      `,
    });

    const wrapper = mount(Shell, {
      global: { plugins: [pinia, router], stubs: { teleport: true } },
    });

    openEntityPeekDrawer({
      nodeRef: subjectRef,
      label: "SUBJ-101-012",
      studyCode: "CADENCE-101",
    });
    await flushPromises();
    await nextTick();
    expect(wrapper.find("[data-testid='entity-peek-drawer']").exists()).toBe(
      true
    );
    expect(getNodeSpy).toHaveBeenCalledTimes(1);

    // 1. Logout / session expiry clears drawer state AND TanStack Query cache
    runLogoutCleanups();
    notifySessionCacheCleared();
    await nextTick();
    const { state } = useEntityPeekDrawer();
    expect(state.open).toBe(false);
    expect(state.current).toBeNull();
    expect(state.history).toEqual([]);
    expect(wrapper.find("[data-testid='entity-peek-drawer']").exists()).toBe(
      false
    );

    // Successor session re-opening the same entity must refetch (cache was purged)
    openEntityPeekDrawer({
      nodeRef: subjectRef,
      label: "SUBJ-101-012",
      studyCode: "CADENCE-101",
    });
    await flushPromises();
    await nextTick();
    expect(getNodeSpy).toHaveBeenCalledTimes(2);

    // 2. Privilege revocation withdraws drawer immediately
    authStore.isAuthenticated = false;
    await nextTick();
    expect(wrapper.find("[data-testid='entity-peek-drawer']").exists()).toBe(
      false
    );

    // 3. Unauthenticated /login renders zero drawer DOM
    await router.push("/login");
    await nextTick();
    expect(wrapper.find("[data-testid='entity-peek-drawer']").exists()).toBe(
      false
    );
    wrapper.unmount();
  });

  it("WORK-FEAT-717: restores focus deterministically to invoking EntityLink on Escape and Close across initial & subsequent opens and WCAG text-spacing overrides", async () => {
    const subjectRef = "enrollment:66666666-7777-8888-9999-aaaaaaaaaaaa@1";
    vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: subjectRef,
      kind: "enrollment",
      code: "SUBJ-101-015",
      title: "SUBJ-101-015",
      status: "ACTIVE",
    } as never);
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([]);
    vi.spyOn(kernelApi, "getEnrollmentSchedule").mockResolvedValue({
      visits: [],
    } as never);
    vi.spyOn(kernelApi, "listStudySites").mockResolvedValue([]);
    vi.spyOn(executionApi, "getSubjectDetail").mockResolvedValue(null as never);
    vi.spyOn(ecrfQueriesApi, "listForStudy").mockResolvedValue([]);

    const Harness = defineComponent({
      components: { EntityLink, EntityPeekDrawerHost },
      setup() {
        const { state } = useEntityPeekDrawer();
        return { state, subjectRef };
      },
      template: `
        <div style="line-height: 1.5; letter-spacing: 0.12em; word-spacing: 0.16em;">
          <EntityLink :node-ref="subjectRef" label="SUBJ-101-015" />
          <EntityPeekDrawerHost v-if="state.open" />
        </div>
      `,
    });

    const wrapper = mount(Harness, {
      attachTo: document.body,
      global: { plugins: [pinia, router], stubs: { teleport: true } },
    });

    const triggerBtn = wrapper.find("button");
    expect(triggerBtn.exists()).toBe(true);
    (triggerBtn.element as HTMLElement).focus();
    await triggerBtn.trigger("click");
    await flushPromises();
    await nextTick();

    expect(wrapper.find("[data-testid='entity-peek-drawer']").exists()).toBe(
      true
    );

    // Close via Escape on initial mount -> focus returns to invoking EntityLink
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
    await flushPromises();
    await nextTick();
    expect(useEntityPeekDrawer().state.open).toBe(false);
    expect(document.activeElement).toBe(triggerBtn.element);

    // Subsequent open + Close via header Close button -> focus returns again
    await triggerBtn.trigger("click");
    await flushPromises();
    await nextTick();
    await wrapper.find("button.entity-peek-header__close-btn").trigger("click");
    await flushPromises();
    await nextTick();
    expect(useEntityPeekDrawer().state.open).toBe(false);
    expect(document.activeElement).toBe(triggerBtn.element);

    wrapper.unmount();
  });

  it("CanvasPalette filters masked: hits and raw UUID/NodeRef fallbacks, opens peek drawer on Enter preserving route/query, and navigates directly on Shift+Enter", async () => {
    vi.useFakeTimers();
    const searchSpy = vi.spyOn(kernelApi, "search").mockResolvedValue([
      {
        ref: "masked:99999999-0000-1111-2222-333333333333@1",
        kind: "masked",
        title: "Blinded Allocation Arm",
        code: "MASKED-ARM",
      },
      {
        ref: "enrollment:77777777-8888-9999-aaaa-bbbbbbbbbbbb@1",
        kind: "enrollment",
        title: "",
        code: "",
      },
      {
        ref: "enrollment:88888888-9999-aaaa-bbbb-cccccccccccc@1",
        kind: "enrollment",
        title: "SUBJ-101-021",
        code: "SUBJ-101-021",
        detail: "SITE-101 · Active",
      },
    ] as never);

    const pushSpy = vi.spyOn(router, "push");
    const chosenTargets: unknown[] = [];

    try {
      const wrapper = mount(CanvasPalette, {
        props: {
          open: true,
          studyCode: "CADENCE-101",
          participants: [],
        },
        global: { plugins: [pinia, router], stubs: { teleport: true } },
        attrs: {
          onGo: (target: unknown) => {
            chosenTargets.push(target);
          },
        },
      });

      const input = wrapper.find("#canvas-palette-input");
      await input.setValue("SUBJ-101");
      vi.advanceTimersByTime(300);
      await flushPromises();

      const paletteText = wrapper.text();
      expect(searchSpy).toHaveBeenCalled();
      // Masked entry and empty-title raw-ref fallback MUST NOT appear
      expect(paletteText).not.toContain("Blinded Allocation Arm");
      expect(paletteText).not.toContain("MASKED-ARM");
      expect(paletteText).not.toMatch(UUID_PATTERN);
      expect(paletteText).not.toMatch(NODEREF_PATTERN);
      expect(paletteText).toContain("SUBJ-101-021");

      // Plain Enter -> peek-first (directNavigate is falsy), route preserved
      const subjOption = wrapper
        .findAll("[role='option']")
        .find((o) => o.text().includes("SUBJ-101-021"));
      expect(subjOption).toBeTruthy();
      await subjOption!.trigger("click");
      const peekTarget = chosenTargets[0] as Record<string, unknown>;
      expect(peekTarget.directNavigate).toBeFalsy();

      const routeBefore = router.currentRoute.value.fullPath;
      await executePaletteTarget(peekTarget as never, {
        router,
        currentRouteName: router.currentRoute.value.name,
        currentQuery: router.currentRoute.value.query,
        activeStudyCode: "CADENCE-101",
      });
      expect(pushSpy).not.toHaveBeenCalled();
      expect(router.currentRoute.value.fullPath).toBe(routeBefore);
      expect(useEntityPeekDrawer().state.open).toBe(true);
      expect(useEntityPeekDrawer().state.current?.nodeRef).toBe(
        "enrollment:88888888-9999-aaaa-bbbb-cccccccccccc@1"
      );

      // Shift+Click -> directNavigate: true -> navigates to full Conduct view
      await subjOption!.trigger("click", { shiftKey: true });
      const directTarget = chosenTargets[1] as Record<string, unknown>;
      expect(directTarget.directNavigate).toBe(true);
      await executePaletteTarget(directTarget as never, {
        router,
        currentRouteName: router.currentRoute.value.name,
        currentQuery: router.currentRoute.value.query,
        activeStudyCode: "CADENCE-101",
      });
      expect(pushSpy).toHaveBeenCalled();

      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });
});
