import { describe, it, expect, beforeEach, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import {
  listQuarantinedOutboxMessages,
  requeueQuarantinedOutboxMessage,
} from "../src/api/notifications";
import { getDemoQuarantineItems } from "../src/api/notificationsDemo";
import { useAuthStore } from "../src/stores/auth";
import { useEtmfStore } from "../src/stores/etmf";
import { useNotificationsStore } from "../src/stores/notifications";

/**
 * #4523: the local demo simulations (demo TMF documents, local notifications) may run only in a
 * demo build, whatever the auth store says. Outside one, a failing gateway must surface as an error.
 */
function failEveryRequest(status) {
  const fetchMock = vi.fn(() =>
    Promise.resolve(
      new Response(JSON.stringify({ detail: `Upstream failure ${status}` }), {
        status,
        headers: { "Content-Type": "application/json" },
      })
    )
  );
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

describe("demo simulations are gated on a demo build (#4523)", () => {
  let authStore;

  beforeEach(() => {
    vi.unstubAllGlobals();
    window.localStorage.clear();
    setActivePinia(createPinia());
    authStore = useAuthStore();
    // Simulate stale/forged store state: demo flag on, no token.
    authStore.isDemoMode = true;
    authStore.token = null;
  });

  it("etmf fetchDocuments does not serve demo documents outside a demo build", async () => {
    failEveryRequest(500);
    const store = useEtmfStore();
    await store.fetchDocuments("01.01.01");
    expect(store.documentsList).toEqual([]);
    expect(window.localStorage.getItem("demo_documents")).toBeNull();
  });

  it("etmf uploadDocument does not fake a successful upload outside a demo build", async () => {
    failEveryRequest(504);
    const store = useEtmfStore();
    await expect(
      store.uploadDocument({
        filename: "protocol.pdf",
        reason_for_change: "Initial upload",
      })
    ).rejects.toMatchObject({ status: 504 });
    expect(window.localStorage.getItem("demo_documents")).toBeNull();
  });

  it("notifications start empty and report a failed fetch outside a demo build", async () => {
    failEveryRequest(500);
    const store = useNotificationsStore();
    expect(store.notifications).toEqual([]);
    await store.fetchNotifications();
    expect(store.notifications).toEqual([]);
    expect(store.errorStatus).toBe(500);
  });

  it("notifications quarantine/requeue throw instead of mutating demo state outside a demo build", async () => {
    failEveryRequest(502);
    const [demoItem] = getDemoQuarantineItems();
    const initialRequeuedAt = demoItem.requeued_at;

    await expect(listQuarantinedOutboxMessages()).rejects.toMatchObject({
      status: 502,
    });
    await expect(
      requeueQuarantinedOutboxMessage({
        quarantineId: demoItem.quarantine_id,
        reason: "Verified webhook recovery",
      })
    ).rejects.toMatchObject({
      status: 502,
    });
    expect(demoItem.requeued_at).toBe(initialRequeuedAt);
  });

  it("the simulations still run in a demo build", async () => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    const fetchMock = failEveryRequest(500);
    setActivePinia(createPinia());
    const auth = useAuthStore();
    auth.isDemoMode = true;
    auth.token = null;

    expect(useNotificationsStore().notifications.length).toBeGreaterThan(0);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
