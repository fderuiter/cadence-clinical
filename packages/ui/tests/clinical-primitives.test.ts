// @vitest-environment jsdom
import { createApp, h, nextTick, ref } from "vue";
import type { VNode } from "vue";
import { afterEach, describe, expect, it, vi } from "vitest";

import { toBeAccessible } from "../accessibility-matcher.js";
import {
  ClinicalAuditViewer,
  ClinicalCodedSelect,
  ClinicalDataGrid,
  ClinicalDateField,
  ClinicalNumericField,
  ClinicalSaveIndicator,
  ClinicalSignatureDialog,
  ClinicalTextField,
} from "../src/clinical";
import type { ClinicalNumericValue } from "../src/clinical";
import {
  parseClinicalDate,
  parseClinicalNumeric,
} from "../src/clinical/field-values";

const cleanup: (() => void)[] = [];
afterEach(() => {
  for (const unmount of cleanup.splice(0)) unmount();
});

function mount(render: () => VNode) {
  const host = document.createElement("main");
  document.body.append(host);
  const app = createApp({ render });
  app.mount(host);
  cleanup.push(() => {
    app.unmount();
    host.remove();
  });
  return host;
}

const signatureProps = {
  open: true,
  canSign: true,
  intent: {
    recordId: "private-record-binding",
    signerId: "private-signer-binding",
    recordLabel: "Visit Notes",
    revision: "3",
    meaning: "Authorship",
    signerName: "Riley Chen",
  },
  state: { status: "idle" },
  requireChangeReason: true,
} as const;

const gridProps = {
  title: "Fasting measurements",
  rowLabel: "Visit",
  columns: [{ key: "glucose", label: "Glucose (mg/dL)", numeric: true }],
  rows: [
    { key: "internal-row-key", label: "Baseline", cells: { glucose: "86.0" } },
  ],
  page: { number: 2, size: 10, totalRecords: 100, windowStart: 2 },
} as const;

const rawAuditKey = "c0914d02-2d4a-4acf-94c8-72c996f09bfa";
const auditProps = {
  title: "Visit note audit history",
  entries: [
    {
      key: rawAuditKey,
      recordLabel: "Visit Notes",
      actionLabel: "Updated",
      actorName: "Riley Chen",
      revision: "3",
      validAt: "2026-12-01T12:00:00Z",
      recordedAt: "2026-12-01T12:02:00Z",
      reason: `Corrected a note on ${rawAuditKey}`,
      integrity: "verified",
    },
  ],
} as const;

const examples: readonly [string, () => VNode][] = [
  [
    "text field",
    () => h(ClinicalTextField, { id: "note", label: "Notes", modelValue: "" }),
  ],
  [
    "numeric field",
    () =>
      h(ClinicalNumericField, {
        id: "glucose",
        label: "Glucose",
        unit: "mg/dL",
        decimalPlaces: 2,
        modelValue: { kind: "not-done" },
        allowedAbsences: ["missing", "not-done"],
      }),
  ],
  [
    "partial date field",
    () =>
      h(ClinicalDateField, {
        id: "visit",
        label: "Visit date",
        modelValue: parseClinicalDate("2024-02"),
      }),
  ],
  [
    "terminology select",
    () =>
      h(ClinicalCodedSelect, {
        id: "method",
        label: "Method",
        modelValue: null,
        options: [{ code: "FST", label: "Fasting" }],
      }),
  ],
  [
    "save indicator",
    () =>
      h(ClinicalSaveIndicator, {
        state: {
          status: "saved",
          snapshot: {
            values: {},
            revision: { version: "2", recordedAt: "2026-12-01T12:01:00Z" },
          },
        },
        timezone: "America/New_York",
      }),
  ],
  [
    "uncertain save indicator",
    () =>
      h(ClinicalSaveIndicator, {
        state: {
          status: "uncertain",
          draft: {},
          base: {
            values: {},
            revision: { version: "1", recordedAt: "2026-12-01T12:00:00Z" },
          },
          message: "Connection dropped before server confirmation",
          attemptedAt: "14:22",
          timezone: "America/New_York",
        },
      }),
  ],
  ["signature dialog", () => h(ClinicalSignatureDialog, signatureProps)],
  ["data grid", () => h(ClinicalDataGrid, gridProps)],
  ["audit viewer", () => h(ClinicalAuditViewer, auditProps)],
];

describe("clinical primitives", () => {
  it.each(examples)("passes axe for the %s", async (_name, render) => {
    const host = mount(render);
    await nextTick();
    const element = document.querySelector("[role=dialog]") ?? host;
    const audit = await toBeAccessible({ element });
    expect(audit.pass, audit.message()).toBe(true);
  });

  it("applies the text length and marks the control invalid while rendering the validation slot", () => {
    const host = mount(() =>
      h(
        ClinicalTextField,
        {
          id: "note",
          label: "Notes",
          modelValue: "Visit",
          maxLength: 12,
          error: "Check the note.",
        },
        {
          validation: ({ message }: { message: string }) =>
            h("span", { class: "extra-detail" }, message),
        }
      )
    );
    expect(host.querySelector("input")?.maxLength).toBe(12);
    expect(host.querySelector("input")?.getAttribute("aria-invalid")).toBe(
      "true"
    );
    expect(host.querySelector(".extra-detail")?.textContent).toBe(
      "Check the note."
    );
  });

  it("preserves typed precision, rejects overprecise measurements, and represents not-done separately", async () => {
    const value = ref<ClinicalNumericValue>({ kind: "empty" });
    const host = mount(() =>
      h(ClinicalNumericField, {
        id: "weight",
        label: "Weight",
        unit: "kg",
        decimalPlaces: 2,
        modelValue: value.value,
        allowedAbsences: ["missing", "not-done"],
        "onUpdate:modelValue": (next: ClinicalNumericValue) => {
          value.value = next;
        },
      })
    );
    expect(parseClinicalNumeric("85.001", 2)).toEqual({
      kind: "invalid",
      text: "85.001",
    });
    expect(parseClinicalNumeric("85.10", 2)).toEqual({
      kind: "measurement",
      text: "85.10",
    });
    const availability = host.querySelector("select")!;
    availability.value = "not-done";
    availability.dispatchEvent(new Event("change", { bubbles: true }));
    await nextTick();
    expect(value.value).toEqual({ kind: "not-done" });
    expect(host.querySelector("input")?.disabled).toBe(true);
    expect(host.querySelector("input")?.getAttribute("data-tabular-nums")).toBe(
      "true"
    );
    availability.value = "";
    availability.dispatchEvent(new Event("change", { bubbles: true }));
    await nextTick();
    expect(value.value).toEqual({ kind: "empty" });
    expect(host.querySelector("input")?.disabled).toBe(false);
  });

  it("retains all three date precisions and rejects impossible calendar days", () => {
    expect(parseClinicalDate("2024")).toMatchObject({
      kind: "date",
      precision: "year",
    });
    expect(parseClinicalDate("2024-02")).toMatchObject({
      kind: "date",
      precision: "month",
    });
    expect(parseClinicalDate("2024-02-29")).toMatchObject({
      kind: "date",
      precision: "day",
    });
    expect(parseClinicalDate("1900-02-29")).toMatchObject({ kind: "invalid" });
    expect(parseClinicalDate("2024-13")).toMatchObject({ kind: "invalid" });
  });

  it("shows terminology labels and emits the chosen code from the keyboard-focusable native select", () => {
    const selectCode = vi.fn();
    const host = mount(() =>
      h(ClinicalCodedSelect, {
        id: "method",
        label: "Method",
        modelValue: null,
        options: [{ code: "FST", label: "Fasting" }],
        "onUpdate:modelValue": selectCode,
      })
    );
    const select = host.querySelector("select")!;
    select.focus();
    expect(document.activeElement).toBe(select);
    expect(select.options[1]?.textContent).toBe("Fasting");
    select.value = "FST";
    select.dispatchEvent(new Event("change", { bubbles: true }));
    expect(selectCode).toHaveBeenCalledWith("FST");
  });

  it("keeps signing meaning separate from the change reason and waits for step-up", async () => {
    const begin = vi.fn();
    const changeReason = ref("");
    mount(() =>
      h(ClinicalSignatureDialog, {
        ...signatureProps,
        changeReason: changeReason.value,
        onBegin: begin,
        "onUpdate:changeReason": (text: string) => {
          changeReason.value = text;
        },
      })
    );
    await nextTick();
    const dialog = document.querySelector("[role=dialog]")!;
    const action =
      dialog.querySelector<HTMLButtonElement>(".signature-action")!;
    expect(action.disabled).toBe(true);
    expect(dialog.textContent).toContain("Signing meaning");
    expect(dialog.textContent).toContain("Authorship");
    expect(dialog.textContent).toContain("Reason for the change");
    expect(dialog.textContent).not.toContain("private-record-binding");
    changeReason.value = "Corrected wording";
    await nextTick();
    action.click();
    expect(begin).toHaveBeenCalledOnce();
  });

  it("requests a server page and exposes absolute row positions for a rendered window", () => {
    const pageChange = vi.fn();
    const host = mount(() =>
      h(ClinicalDataGrid, { ...gridProps, "onPage-change": pageChange })
    );
    expect(host.querySelector("table")?.getAttribute("aria-rowcount")).toBe(
      "101"
    );
    expect(host.querySelector("tbody tr")?.getAttribute("aria-rowindex")).toBe(
      "14"
    );
    expect(host.textContent).not.toContain("internal-row-key");
    const next = Array.from(host.querySelectorAll("button")).find(
      (button) => button.textContent?.trim() === "Next"
    );
    next?.focus();
    expect(document.activeElement).toBe(next);
    next?.click();
    expect(pageChange).toHaveBeenCalledWith(3);
  });

  it("renders both audit times and server-supplied chain status without exposing a UUID", () => {
    const host = mount(() => h(ClinicalAuditViewer, auditProps));
    expect(
      Array.from(host.querySelectorAll("time"), (time) => time.dateTime)
    ).toEqual(["2026-12-01T12:00:00Z", "2026-12-01T12:02:00Z"]);
    expect(host.textContent).toContain("Audit chain verified");
    expect(host.innerHTML).not.toContain(rawAuditKey);
  });

  it("renders uncertain save status with IANA timezone and emits verify and retry actions", () => {
    const onVerify = vi.fn();
    const onRetry = vi.fn();
    const host = mount(() =>
      h(ClinicalSaveIndicator, {
        state: {
          status: "uncertain",
          draft: { note: "BP 122/78" },
          base: {
            values: { note: "BP 120/76" },
            revision: { version: "1", recordedAt: "2026-12-01T12:00:00Z" },
          },
          message: "Connection dropped before server confirmation",
          attemptedAt: "14:22",
          timezone: "America/New_York",
        },
        onVerify,
        onRetry,
      })
    );
    const statusEl = host.querySelector("[role=status]");
    expect(statusEl?.getAttribute("aria-live")).toBe("polite");
    expect(statusEl?.textContent).toContain("Save status unconfirmed");
    expect(statusEl?.textContent).toContain("14:22 America/New_York");
    const buttons = Array.from(host.querySelectorAll("button"));
    const verifyBtn = buttons.find((b) =>
      b.textContent?.includes("Verify status")
    );
    const retryBtn = buttons.find((b) => b.textContent?.includes("Retry save"));
    expect(verifyBtn).toBeTruthy();
    expect(retryBtn).toBeTruthy();
    verifyBtn?.click();
    retryBtn?.click();
    expect(onVerify).toHaveBeenCalledOnce();
    expect(onRetry).toHaveBeenCalledOnce();
  });
});
