import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { defineComponent, h, nextTick, ref } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import ConfirmationDialogHost from "../src/components/ConfirmationDialogHost.vue";
import {
  confirmDepartureOnce,
  provideDirtyBranchBoundary,
  useUnsavedNavigationGuard,
  type DirtyBranchBoundary,
} from "../src/composables/useUnsavedNavigationGuard";
import { useAuthStore } from "../src/stores/auth.js";

describe("WORK-FEAT-709: Hierarchical dirty-branch registry & exactly-once departure guard", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });

  afterEach(() => {
    // Clean up any leftover teleported overlays from document.body
    document.body.innerHTML = "";
  });

  it("coalesces concurrent departure triggers into a single accessible ConfirmationDialogHost alertdialog", async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const dialogWrapper = mount(ConfirmationDialogHost, {
      global: { plugins: [pinia] },
      attachTo: document.body,
    });

    const copy = {
      title: "Unsaved clinical changes",
      message: "Leave without saving or stay on form?",
      confirmLabel: "Leave without saving",
      cancelLabel: "Stay on form",
    };

    const p1 = confirmDepartureOnce(copy);
    const p2 = confirmDepartureOnce(copy);
    const p3 = confirmDepartureOnce(copy);
    await nextTick();

    const dialogs = document.body.querySelectorAll('[role="alertdialog"]');
    expect(dialogs.length).toBe(1);

    const cancelBtn = document.body.querySelector(
      ".btn-cancel"
    ) as HTMLButtonElement | null;
    expect(cancelBtn).not.toBeNull();
    cancelBtn!.click();
    await nextTick();

    const results = await Promise.all([p1, p2, p3]);
    expect(results).toEqual([false, false, false]);

    dialogWrapper.unmount();
  });

  it("aggregates dirty descendants across nested boundaries and cancels or confirms cleanly", async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore(pinia);
    authStore.isAuthenticated = true;

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/workspace",
          name: "workspace",
          component: { template: "<div />" },
        },
        {
          path: "/overview",
          name: "overview",
          component: { template: "<div />" },
        },
        {
          path: "/forbidden",
          name: "forbidden",
          component: { template: "<div />" },
        },
      ],
    });
    await router.push("/workspace");
    await router.isReady();

    let rootBoundary!: DirtyBranchBoundary;
    const drawerDirty = ref(true);
    const drawerDiscarded = vi.fn();
    let triggerDrawerClose!: () => Promise<boolean>;

    const ChildDrawer = defineComponent({
      setup() {
        const { confirmDrawerClose } = useUnsavedNavigationGuard({
          contextLabel: "EHR reconciliation drawer",
          isDirty: drawerDirty,
          dialogCopy: {
            title: "Unsaved EHR Reconciliation Changes",
            message: "Discard unsaved EHR reconciliation decisions?",
            confirmLabel: "Discard and close",
            cancelLabel: "Stay in drawer",
          },
          onConfirmedDiscard: () => {
            drawerDiscarded();
            drawerDirty.value = false;
          },
        });
        triggerDrawerClose = confirmDrawerClose;
        return () => h("div", { class: "child-drawer" });
      },
    });

    const RootShell = defineComponent({
      setup() {
        rootBoundary = provideDirtyBranchBoundary("Cadence Workspace");
        return () => h("div", [h(ConfirmationDialogHost), h(ChildDrawer)]);
      },
    });

    const wrapper = mount(RootShell, {
      global: { plugins: [pinia, router] },
      attachTo: document.body,
    });

    expect(rootBoundary.hasDirtyDescendants()).toBe(true);
    expect(rootBoundary.getDirtyParticipants()).toHaveLength(1);

    // Concurrent route leave + drawer close coalesce into ONE alertdialog
    const navPromise = router.push("/overview");
    const drawerPromise = triggerDrawerClose();
    await nextTick();
    await flushPromises();

    const dialogs = document.body.querySelectorAll('[role="alertdialog"]');
    expect(dialogs.length).toBe(1);

    // Cancel preserves edits and aborts departure
    const cancelBtn = document.body.querySelector(
      ".btn-cancel"
    ) as HTMLButtonElement | null;
    expect(cancelBtn).not.toBeNull();
    cancelBtn!.click();
    await flushPromises();

    const drawerClosed = await drawerPromise;
    await navPromise;
    expect(drawerClosed).toBe(false);
    expect(drawerDirty.value).toBe(true);
    expect(drawerDiscarded).not.toHaveBeenCalled();
    expect(router.currentRoute.value.path).toBe("/workspace");

    // Confirming closes once and navigates
    const navConfirmPromise = router.push("/overview");
    await nextTick();
    await flushPromises();
    const confirmBtn = document.body.querySelector(
      ".btn-confirm"
    ) as HTMLButtonElement | null;
    expect(confirmBtn).not.toBeNull();
    confirmBtn!.click();
    await navConfirmPromise;
    await flushPromises();

    expect(drawerDiscarded).toHaveBeenCalledTimes(1);
    expect(drawerDirty.value).toBe(false);
    expect(router.currentRoute.value.path).toBe("/overview");

    wrapper.unmount();
  });

  it("stands down automatically during RBAC /forbidden redirects, session expiry, and confirmed sign-out", async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore(pinia);
    authStore.isAuthenticated = true;

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/ecrf", name: "ecrf", component: { template: "<div />" } },
        {
          path: "/forbidden",
          name: "forbidden",
          component: { template: "<div />" },
        },
        { path: "/login", name: "login", component: { template: "<div />" } },
      ],
    });
    await router.push("/ecrf");
    await router.isReady();

    const dirty = ref(true);
    const DirtyView = defineComponent({
      setup() {
        useUnsavedNavigationGuard({
          contextLabel: "eCRF form",
          isDirty: dirty,
          dialogCopy: {
            title: "Unsaved eCRF Changes",
            message: "Leave without saving?",
          },
        });
        return () => h("div", [h(ConfirmationDialogHost)]);
      },
    });

    const wrapper = mount(DirtyView, {
      global: { plugins: [pinia, router] },
      attachTo: document.body,
    });

    // 1. RBAC /forbidden redirect stands down without prompting
    await router.push("/forbidden");
    expect(router.currentRoute.value.path).toBe("/forbidden");
    expect(document.body.querySelectorAll('[role="alertdialog"]').length).toBe(
      0
    );

    // Return to /ecrf
    dirty.value = false;
    await router.push("/ecrf");
    dirty.value = true;

    // 2. Involuntary session expiry stands down without prompting
    authStore.sessionExpired = true;
    await router.push("/login");
    expect(router.currentRoute.value.path).toBe("/login");
    expect(document.body.querySelectorAll('[role="alertdialog"]').length).toBe(
      0
    );

    // 3. Confirmed sign-out stands down without prompting
    authStore.sessionExpired = false;
    dirty.value = false;
    await router.push("/ecrf");
    dirty.value = true;
    authStore.isLoggingOut = true;
    await router.push("/login");
    expect(router.currentRoute.value.path).toBe("/login");
    expect(document.body.querySelectorAll('[role="alertdialog"]').length).toBe(
      0
    );

    wrapper.unmount();
  });
});
