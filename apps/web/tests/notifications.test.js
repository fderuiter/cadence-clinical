import { describe, it, expect, beforeEach, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { QueryClient, VueQueryPlugin } from "@tanstack/vue-query";
import { notificationOpsQueryClient } from "../src/api/notifications";
import NotificationsView from "../src/views/NotificationsView.vue";

vi.mock("../src/utils/demoMode", () => ({
  isDemoBuild: () => false,
}));

const mockGet = vi.fn();
const mockPost = vi.fn();

vi.mock("../src/api/client", async (importOriginal) => {
  const actual = await importOriginal();
  return {
    ...actual,
    createOpenApiClient: () => ({
      GET: (...args) => mockGet(...args),
      POST: (...args) => mockPost(...args),
    }),
  };
});

function okResponse(data) {
  return Promise.resolve({
    data,
    error: undefined,
    response: new Response(JSON.stringify(data), {
      status: 200,
      headers: { "Content-Type": "application/json" },
    }),
  });
}

function errorResponse(status, title, detail) {
  const payload = { title, detail, status };
  return Promise.resolve({
    data: undefined,
    error: payload,
    response: new Response(JSON.stringify(payload), {
      status,
      headers: { "Content-Type": "application/problem+json" },
    }),
  });
}

function sampleDeliveriesPage() {
  return {
    correlation_id: "corr-1",
    total_count: 2,
    limit: 100,
    offset: 0,
    items: [
      {
        delivery_id: "0194b100-0001-7000-8000-000000000001",
        subscription_id: "0194b000-0001-7000-8000-000000000001",
        event_id: "0194b010-0001-7000-8000-000000000001",
        event_type: "EconsentReconsentRequired",
        subject_ref: "enrollment:101",
        aggregate_version: 1,
        channel_kind: "Webhook",
        endpoint: "Site 101 Coordinator",
        eligible_at: "2026-12-20T14:18:00Z",
        deduplication_key: "k1",
        status: "Delivered",
        attempts: 1,
        max_attempts: 5,
        next_attempt_at: null,
        delivered_at: "2026-12-20T14:18:00Z",
        failed_at: null,
        last_error: null,
      },
      {
        delivery_id: "0194b100-0002-7000-8000-000000000002",
        subscription_id: "0194b000-0002-7000-8000-000000000002",
        event_id: "0194b010-0001-7000-8000-000000000001",
        event_type: "EconsentReconsentRequired",
        subject_ref: "enrollment:101",
        aggregate_version: 1,
        channel_kind: "Webhook",
        endpoint: "Central Safety Desk",
        eligible_at: "2026-12-20T14:18:00Z",
        deduplication_key: "k2",
        status: "RetryScheduled",
        attempts: 2,
        max_attempts: 5,
        next_attempt_at: "2026-12-20T14:26:00Z",
        delivered_at: null,
        failed_at: null,
        last_error: "HTTP 503 Upstream timeout",
      },
    ],
  };
}

function sampleQuarantinePage() {
  return {
    correlation_id: "corr-q-1",
    total_count: 1,
    limit: 100,
    offset: 0,
    items: [
      {
        quarantine_id: "0194b200-0001-7000-8000-000000000001",
        outbox_message_id: "0194b210-0001-7000-8000-000000000001",
        event_id: "0194b220-0001-7000-8000-000000000001",
        stream_key: "study:CADENCE-101:site:SITE-101",
        event_type: "EconsentReconsentRequired",
        attempts: 5,
        reason: "MaxAttemptsExceeded",
        last_error: "TLS handshake failed",
        enqueued_at: "2026-12-20T13:40:00Z",
        quarantined_at: "2026-12-20T14:12:00Z",
        requeued_at: null,
        requeued_by: null,
        requeue_reason: null,
      },
    ],
  };
}

function mountView() {
  notificationOpsQueryClient.clear();
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });
  return mount(NotificationsView, {
    global: {
      plugins: [[VueQueryPlugin, { queryClient }]],
      stubs: {
        ClinicalDrawer: {
          props: ["open", "title"],
          emits: ["close"],
          template:
            '<div v-if="open" data-testid="requeue-drawer"><h2>{{ title }}</h2><slot /><slot name="footer" :close="() => $emit(\'close\')" /></div>',
        },
        ClinicalIcon: true,
      },
    },
  });
}

describe("NotificationsView operational console (WORK-FEAT-776 & WORK-FEAT-777)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockGet.mockImplementation((path) => {
      if (path === "/api/v1/kernel/operations/notifications/deliveries") {
        return okResponse(sampleDeliveriesPage());
      }
      if (path === "/api/v1/kernel/operations/outbox/quarantine") {
        return okResponse(sampleQuarantinePage());
      }
      throw new Error(`Unexpected legacy or unknown GET path: ${path}`);
    });
  });

  it("renders recipient deliveries via Kernel operations API with zero legacy /api/v1/notifications calls", async () => {
    const wrapper = mountView();
    await flushPromises();

    expect(mockGet).toHaveBeenCalledWith(
      "/api/v1/kernel/operations/notifications/deliveries",
      expect.any(Object)
    );
    expect(mockGet).not.toHaveBeenCalledWith(
      "/api/v1/notifications",
      expect.anything()
    );

    const text = wrapper.text();
    expect(text).toContain("Deferred Notifications & Outbox Operations");
    expect(text).toContain("Site 101 Coordinator");
    expect(text).toContain("Central Safety Desk");
    expect(text).toContain("Delivered");
    expect(text).toContain("Retry Scheduled");
    expect(text).toContain("1 / 5");
    expect(text).toContain("2 / 5");
    expect(text).toContain("HTTP 503 Upstream timeout");
    expect(text).toContain(
      "1 quarantined outbox event is holding back aggregate streams."
    );
  });

  it("passes status and channel filters to Kernel deliveries query and resets cleanly", async () => {
    const wrapper = mountView();
    await flushPromises();

    await wrapper.find("#filter-status").setValue("FailedTerminal");
    await flushPromises();
    expect(mockGet).toHaveBeenCalledWith(
      "/api/v1/kernel/operations/notifications/deliveries",
      expect.objectContaining({
        params: {
          query: expect.objectContaining({ status: "FailedTerminal" }),
        },
      })
    );

    await wrapper.find("#btn-reset-filters").trigger("click");
    await flushPromises();
    expect(wrapper.find("#filter-status").element.value).toBe("");
  });

  it("displays 403 Forbidden access denied state when operator authority is absent", async () => {
    mockGet.mockImplementation((path) => {
      if (path === "/api/v1/kernel/operations/notifications/deliveries") {
        return errorResponse(
          403,
          "Forbidden",
          "Missing core.operations.manage"
        );
      }
      return okResponse({
        correlation_id: "q",
        total_count: 0,
        limit: 100,
        offset: 0,
        items: [],
      });
    });

    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.find("#notifications-error-403").exists()).toBe(true);
    expect(wrapper.text()).toContain("403 Forbidden");
  });

  it("opens Quarantined Outbox tab, requeues with audit reason, and handles 409 Conflict", async () => {
    mockPost.mockResolvedValueOnce(
      okResponse({
        correlation_id: "req-1",
        item: {
          ...sampleQuarantinePage().items[0],
          requeued_at: "2026-12-20T15:00:00Z",
          requeued_by: "ops.admin",
          requeue_reason: "Certificate renewed",
        },
      })
    );

    const wrapper = mountView();
    await flushPromises();

    await wrapper.find("#btn-review-quarantined").trigger("click");
    await flushPromises();

    expect(wrapper.find("#quarantined-outbox-table").exists()).toBe(true);
    expect(wrapper.text()).toContain("study / CADENCE-101 / site / SITE-101");

    await wrapper.find("#quarantined-outbox-table button").trigger("click");
    await flushPromises();

    expect(wrapper.find('[data-testid="requeue-drawer"]').exists()).toBe(true);
    await wrapper.find("#requeue-reason-input").setValue("Certificate renewed");
    await wrapper.find("#btn-confirm-requeue").trigger("click");
    await flushPromises();

    expect(mockPost).toHaveBeenCalledWith(
      "/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
      expect.objectContaining({
        params: {
          path: { quarantineId: "0194b200-0001-7000-8000-000000000001" },
        },
        body: { reason: "Certificate renewed" },
      })
    );
    expect(wrapper.text()).toContain("Requeued eConsent Re-consent Required");

    // Verify 409 Conflict feedback on competing claim
    mockPost.mockResolvedValueOnce(
      errorResponse(409, "Conflict", "Already requeued concurrently")
    );
    await wrapper.find("#quarantined-outbox-table button").trigger("click");
    await flushPromises();
    await wrapper.find("#requeue-reason-input").setValue("Retry again");
    await wrapper.find("#btn-confirm-requeue").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("409 Conflict");
  });
});
