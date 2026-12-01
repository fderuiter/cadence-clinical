// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { createApp, h, nextTick, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalDropzone,
  ClinicalFieldLayout,
  ClinicalLiveRegion,
  EmptyState,
  useStatusAnnouncer,
} from "../index.js";
import { toBeAccessible } from "../accessibility-matcher.js";

describe("ClinicalLiveRegion, useStatusAnnouncer & WCAG 4.1.3 Primitives", () => {
  const mounted = [];

  function mountHost(renderSetup) {
    const host = document.createElement("div");
    document.body.appendChild(host);
    const app = createApp({ setup: renderSetup });
    app.mount(host);
    mounted.push({ app, host });
    return host;
  }

  afterEach(() => {
    vi.useRealTimers();
    while (mounted.length > 0) {
      const { app, host } = mounted.pop();
      app.unmount();
      host.remove();
    }
  });

  it("keeps polite and assertive live containers mounted in the DOM before text updates and separates sibling actions", async () => {
    const message = ref("");
    const tone = ref("info");

    const host = mountHost(
      () => () =>
        h(
          ClinicalLiveRegion,
          {
            id: "filter-live-strip",
            variant: "strip",
            tone: tone.value,
            message: message.value,
          },
          {
            actions: () =>
              h(
                "button",
                { type: "button", id: "btn-reset-filters" },
                "Reset All Filters"
              ),
          }
        )
    );

    await nextTick();

    const politeHost = host.querySelector('[role="status"]');
    const assertiveHost = host.querySelector('[role="alert"]');
    expect(politeHost).not.toBeNull();
    expect(assertiveHost).not.toBeNull();
    expect(politeHost.getAttribute("aria-live")).toBe("polite");
    expect(assertiveHost.getAttribute("aria-live")).toBe("assertive");
    expect(politeHost.textContent.trim()).toBe("");
    expect(assertiveHost.textContent.trim()).toBe("");

    // Mutate to polite filter update — same DOM node updates in place
    message.value = "Showing 4 of 18 documents matching 'Protocol'";
    tone.value = "success";
    await nextTick();

    expect(host.querySelector('[role="status"]')).toBe(politeHost);
    expect(politeHost.getAttribute("id")).toBe("filter-live-strip");
    expect(politeHost.textContent).toContain(
      "Showing 4 of 18 documents matching 'Protocol'"
    );

    // Sibling action button must NOT sit inside the atomic role="status" or role="alert" container
    const resetBtn = host.querySelector("#btn-reset-filters");
    expect(resetBtn).not.toBeNull();
    expect(politeHost.contains(resetBtn)).toBe(false);
    expect(assertiveHost.contains(resetBtn)).toBe(false);

    // Switch to error outcome — routes to pre-mounted assertive role="alert" host without aria-live="polite"
    tone.value = "error";
    message.value = "Failed to load protocol binder.";
    await nextTick();

    expect(host.querySelector('[role="alert"]')).toBe(assertiveHost);
    expect(assertiveHost.getAttribute("id")).toBe("filter-live-strip");
    expect(assertiveHost.getAttribute("aria-live")).toBe("assertive");
    expect(assertiveHost.textContent).toContain(
      "Failed to load protocol binder."
    );
    expect(politeHost.textContent.trim()).toBe("");

    // Supports sr-only announcer mode
    const srHost = mountHost(
      () => () =>
        h(ClinicalLiveRegion, {
          id: "sr-announcer",
          variant: "sr-only",
          politeness: "polite",
          message: "3 procedures found",
        })
    );
    await nextTick();
    const srRoot = srHost.querySelector(".clinical-live-region");
    expect(srRoot.classList.contains("sr-only")).toBe(true);
    expect(srHost.querySelector("#sr-announcer")?.textContent).toContain(
      "3 procedures found"
    );

    const a11y = await toBeAccessible({ element: host });
    expect(a11y.pass, a11y.message()).toBe(true);
  });

  it("debounces rapid polite updates and clears/re-applies identical consecutive messages across ticks in useStatusAnnouncer", async () => {
    vi.useFakeTimers();

    let api;
    const host = mountHost(() => {
      api = useStatusAnnouncer({ debounceMs: 150 });
      return () =>
        h(ClinicalLiveRegion, {
          id: "announcer-probe",
          variant: "sr-only",
          politeness: api.politeness.value,
          message: api.message.value,
        });
    });

    await nextTick();

    api.announcePolite("Showing 12 results");
    api.announcePolite("Showing 5 results");
    api.announcePolite("Showing 2 results");

    expect(api.politeMessage.value).toBe("");
    vi.advanceTimersByTime(149);
    expect(api.politeMessage.value).toBe("");

    vi.advanceTimersByTime(1);
    await nextTick();
    expect(api.politeMessage.value).toBe("Showing 2 results");
    expect(host.querySelector("#announcer-probe")?.textContent).toBe(
      "Showing 2 results"
    );

    // Identical consecutive message clears synchronously then re-applies on nextTick
    api.announcePolite("Showing 2 results", { immediate: true });
    expect(api.politeMessage.value).toBe("");
    await nextTick();
    expect(api.politeMessage.value).toBe("Showing 2 results");

    // Assertive announcements fire immediately by default and re-announce identical errors
    api.announceAssertive("Invalid 6-digit PIN.");
    expect(api.assertiveMessage.value).toBe("Invalid 6-digit PIN.");
    expect(api.politeness.value).toBe("assertive");

    api.announceAssertive("Invalid 6-digit PIN.");
    expect(api.assertiveMessage.value).toBe("");
    await nextTick();
    expect(api.assertiveMessage.value).toBe("Invalid 6-digit PIN.");

    // Pending debounce can be flushed or cleared
    api.announcePolite("Filtered to 9 results");
    api.flush();
    expect(api.politeMessage.value).toBe("Filtered to 9 results");

    api.clear();
    expect(api.politeMessage.value).toBe("");
    expect(api.assertiveMessage.value).toBe("");
  });

  it("sets aria-busy while loading and keeps a polite status summary mounted across single-page, external, #pagination, and empty states in ClinicalDataTable", async () => {
    const loading = ref(true);
    const rows = ref([{ id: "DOC-1", title: "Protocol v1" }]);

    const host = mountHost(
      () => () =>
        h(ClinicalDataTable, {
          title: "Study Documents",
          columns: [
            { key: "id", label: "ID", rowHeader: true },
            { key: "title", label: "Title" },
          ],
          data: rows.value,
          loading: loading.value,
          pageSize: 10,
        })
    );

    await nextTick();

    const region = host.querySelector('[role="region"]');
    const table = host.querySelector("table.clinical-table");
    const statusEl = host.querySelector('[role="status"]');

    expect(region?.getAttribute("aria-busy")).toBe("true");
    expect(table?.getAttribute("aria-busy")).toBe("true");
    expect(statusEl).not.toBeNull();
    expect(statusEl?.textContent).toContain("Loading Study Documents");

    // Single-page state keeps the exact same role="status" node mounted
    loading.value = false;
    await nextTick();
    expect(region?.hasAttribute("aria-busy")).toBe(false);
    expect(host.querySelector('[role="status"]')).toBe(statusEl);
    expect(statusEl?.textContent?.trim()).toBe("1 record(s)");

    // Empty state keeps the exact same role="status" node mounted
    rows.value = [];
    await nextTick();
    expect(host.querySelector('[role="status"]')).toBe(statusEl);
    expect(statusEl?.textContent?.trim()).toBe("No clinical records found.");

    // Custom #pagination slot ALSO keeps a polite status summary mounted
    const customSlotHost = mountHost(
      () => () =>
        h(
          ClinicalDataTable,
          {
            title: "Custom Paginated Table",
            columns: [{ key: "id", label: "ID" }],
            data: [{ id: "ROW-1" }],
          },
          {
            pagination: ({ totalRecords }) =>
              h("div", { class: "custom-pager" }, `Total: ${totalRecords}`),
          }
        )
    );
    await nextTick();
    expect(customSlotHost.querySelector(".custom-pager")?.textContent).toBe(
      "Total: 1"
    );
    const slotLiveSummary = customSlotHost.querySelector('[role="status"]');
    expect(slotLiveSummary).not.toBeNull();
    expect(slotLiveSummary?.textContent?.trim()).toBe("1 record(s)");
  });

  it("supports polite status announcements in EmptyState while keeping role=region as default", async () => {
    const staticHost = mountHost(
      () => () =>
        h(EmptyState, {
          title: "No Studies Yet",
          message: "Create your first study.",
        })
    );
    await nextTick();
    expect(
      staticHost.querySelector(".empty-state-container")?.getAttribute("role")
    ).toBe("region");
    expect(staticHost.querySelector('[role="status"]')).toBeNull();

    const filteredHost = mountHost(
      () => () =>
        h(EmptyState, {
          live: true,
          title: "No Matching Queries",
          message: "No queries match your active filter.",
          actionText: "Clear Filter",
        })
    );
    await nextTick();
    const politeStatus = filteredHost.querySelector('[role="status"]');
    expect(politeStatus).not.toBeNull();
    expect(politeStatus?.getAttribute("aria-live")).toBe("polite");
    expect(politeStatus?.textContent).toContain("No Matching Queries");
    const actionBtn = filteredHost.querySelector(".empty-state-btn");
    expect(actionBtn).not.toBeNull();
    expect(politeStatus?.contains(actionBtn)).toBe(false);
  });

  it("keeps .clinical-dropzone-selected mounted in ClinicalDropzone and announces both selection and removal", async () => {
    const hasSelection = ref(false);
    const fileName = ref("");

    const host = mountHost(
      () => () =>
        h(
          ClinicalDropzone,
          {
            inputId: "protocol-file-input",
            promptText: "Upload protocol PDF",
            hasSelection: hasSelection.value,
            removable: true,
            onFileSelected: (file) => {
              fileName.value = file.name;
              hasSelection.value = true;
            },
            onRemove: () => {
              fileName.value = "";
              hasSelection.value = false;
            },
          },
          {
            selected: () => h("span", {}, `Selected: ${fileName.value}`),
          }
        )
    );

    await nextTick();
    const statusNode = host.querySelector(".clinical-dropzone-selected");
    expect(statusNode).not.toBeNull();
    expect(statusNode?.getAttribute("role")).toBe("status");
    expect(statusNode?.getAttribute("aria-live")).toBe("polite");
    expect(statusNode?.textContent?.trim()).toBe("");

    // Select a file -> mutates pre-existing role="status" node
    const input = host.querySelector("#protocol-file-input");
    const mockFile = new File(["%PDF-1.7"], "protocol-amendment-3.pdf", {
      type: "application/pdf",
    });
    Object.defineProperty(input, "files", {
      value: [mockFile],
      configurable: true,
    });
    input.dispatchEvent(new Event("change"));
    await nextTick();

    expect(host.querySelector(".clinical-dropzone-selected")).toBe(statusNode);
    expect(statusNode?.textContent).toContain(
      "Selected: protocol-amendment-3.pdf"
    );

    // Remove the file -> mutates the SAME pre-existing role="status" node with removal confirmation
    const removeBtn = host.querySelector(".clinical-dropzone-remove-btn");
    expect(removeBtn).not.toBeNull();
    removeBtn.click();
    await nextTick();

    expect(host.querySelector(".clinical-dropzone-selected")).toBe(statusNode);
    expect(statusNode?.textContent).toContain("Selected file removed.");
  });

  it("renders ClinicalFieldLayout validation errors inside a persistent role=alert container without aria-live=polite", async () => {
    const error = ref(null);

    const host = mountHost(
      () => () =>
        h(
          ClinicalFieldLayout,
          {
            id: "visit-date",
            label: "Visit Date",
            error: error.value,
          },
          {
            default: ({ id, describedBy, hasError }) =>
              h("input", {
                id,
                "aria-describedby": describedBy,
                "aria-invalid": hasError ? "true" : undefined,
              }),
          }
        )
    );

    await nextTick();
    const alertHost = host.querySelector(".clinical-field-alert-host");
    expect(alertHost).not.toBeNull();
    expect(alertHost?.getAttribute("role")).toBe("alert");
    expect(alertHost?.hasAttribute("aria-live")).toBe(false);
    expect(host.querySelector(".validation-error-msg")).toBeNull();

    error.value = "Visit Date is required.";
    await nextTick();

    expect(host.querySelector(".clinical-field-alert-host")).toBe(alertHost);
    const errMsg = host.querySelector("#validation-error-visit-date");
    expect(errMsg).not.toBeNull();
    expect(alertHost?.contains(errMsg)).toBe(true);
    expect(errMsg?.getAttribute("aria-live")).toBeNull();
  });
});
