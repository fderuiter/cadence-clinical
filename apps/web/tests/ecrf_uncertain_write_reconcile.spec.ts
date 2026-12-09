import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { defineComponent, h, reactive } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { ApiError } from "../src/api/client";
import {
  ecrfFormsApi,
  type EcrfForm,
  type EcrfFormSaved,
} from "../src/api/ecrfFormsApi";
import { useEcrfForm } from "../src/composables/useEcrfForm";
import { useEcrfSdv } from "../src/composables/useEcrfSdv";
import { useFormQueries } from "../src/composables/useFormQueries";
import EcrfItemTable from "../src/components/ecrf/EcrfItemTable.vue";

function makeForm(overrides: Partial<EcrfForm> = {}): EcrfForm {
  return {
    form_id: "01950000-0000-7000-8000-000000000715",
    enrollment_id: "01950000-0000-7000-8000-000000000003",
    collection_spec_id: "VS",
    collection_title: "Vital Signs",
    planned_activity_id: "ACT-VS-01",
    collected_at: "2026-12-09T19:20:00Z",
    status: "InProgress",
    version: 4,
    content_hash: "sha256:rev4",
    complete: false,
    locks: [],
    signatures: [],
    assertions: [],
    site_timezone: "America/New_York",
    items: [
      {
        item_id: "SYSBP",
        label: "Systolic Blood Pressure",
        value_type: "quantity",
        unit: "mmHg",
        required: true,
        value: { type: "quantity", value: 118, unit: "mmHg" },
        revision: 4,
        recorded_at: "2026-12-09T19:20:00Z",
      },
    ],
    ...overrides,
  } as EcrfForm;
}

function makeSavedResponse(form: EcrfForm): EcrfFormSaved {
  return {
    form_id: form.form_id,
    version: form.version,
    values: form.items.map((item) => ({
      item_id: item.item_id,
      value: item.value,
      revision: item.revision,
      changed: true,
    })),
    form,
  } as unknown as EcrfFormSaved;
}

describe("WORK-FEAT-715: eCRF uncertain write status & idempotent reconnect reconciliation", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("maps network drop (ApiError.status === null) to uncertain status, retains idempotency key, and reconciles read-only on reconnect", async () => {
    const initialForm = makeForm();
    const committedForm = makeForm({
      version: 5,
      content_hash: "sha256:rev5",
      items: [
        {
          ...initialForm.items[0],
          value: { type: "quantity", value: 126, unit: "mmHg" },
          revision: 5,
        },
      ],
    });

    const getFormSpy = vi
      .spyOn(ecrfFormsApi, "getForm")
      .mockResolvedValueOnce(initialForm)
      .mockResolvedValueOnce(initialForm) // First online check: not yet committed
      .mockResolvedValueOnce(committedForm); // Manual Verify status: server confirmed commit

    const saveValuesSpy = vi
      .spyOn(ecrfFormsApi, "saveValues")
      .mockRejectedValueOnce(new ApiError("Network connection dropped", null));

    let composable!: ReturnType<typeof useEcrfForm>;
    const Harness = defineComponent({
      setup() {
        composable = useEcrfForm();
        return () => h("div");
      },
    });
    const wrapper = mount(Harness);

    await composable.load(initialForm.form_id);
    composable.entries["SYSBP"].text = "126";
    expect(composable.dirty.value).toBe(true);

    // Trigger save that drops mid-flight
    await composable.save("Updated systolic BP from source");
    expect(composable.outcome.value?.kind).toBe("uncertain");
    if (composable.outcome.value?.kind === "uncertain") {
      expect(composable.outcome.value.timezone).toBe("America/New_York");
      expect(composable.outcome.value.attemptedAt).toMatch(/\d{2}:\d{2}/);
    }
    expect(composable.dirty.value).toBe(true);
    expect(saveValuesSpy).toHaveBeenCalledTimes(1);

    // Reconnection event triggers read-only getForm check, NEVER blind write replay
    window.dispatchEvent(new Event("online"));
    await flushPromises();
    expect(getFormSpy).toHaveBeenCalledTimes(2);
    expect(saveValuesSpy).toHaveBeenCalledTimes(1);
    expect(composable.outcome.value?.kind).toBe("uncertain");

    // Manual Verify status finds committed revision on server -> transitions cleanly to saved
    const reconciled = await composable.reconcilePendingSave();
    expect(reconciled?.kind).toBe("saved");
    expect(getFormSpy).toHaveBeenCalledTimes(3);
    expect(saveValuesSpy).toHaveBeenCalledTimes(1);
    expect(composable.outcome.value?.kind).toBe("saved");
    expect(composable.dirty.value).toBe(false);
    expect(composable.form.value?.version).toBe(5);

    wrapper.unmount();
  });

  it("replays the exact preserved idempotency key on manual Retry save without creating a duplicate write", async () => {
    const initialForm = makeForm();
    const savedForm = makeForm({
      version: 5,
      content_hash: "sha256:rev5",
      items: [
        {
          ...initialForm.items[0],
          value: { type: "quantity", value: 130, unit: "mmHg" },
          revision: 5,
        },
      ],
    });

    vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(initialForm);
    const saveValuesSpy = vi
      .spyOn(ecrfFormsApi, "saveValues")
      .mockRejectedValueOnce(new ApiError("Connection reset", null))
      .mockResolvedValueOnce(makeSavedResponse(savedForm));

    let composable!: ReturnType<typeof useEcrfForm>;
    const Harness = defineComponent({
      setup() {
        composable = useEcrfForm();
        return () => h("div");
      },
    });
    const wrapper = mount(Harness);

    await composable.load(initialForm.form_id);
    composable.entries["SYSBP"].text = "130";
    await composable.save("Verified repeat reading");
    expect(composable.outcome.value?.kind).toBe("uncertain");

    const firstKey = saveValuesSpy.mock.calls[0]?.[0]?.idempotencyKey;
    expect(typeof firstKey).toBe("string");
    expect(firstKey!.length).toBeGreaterThan(8);

    await composable.retryPendingSave();
    expect(saveValuesSpy).toHaveBeenCalledTimes(2);
    const secondKey = saveValuesSpy.mock.calls[1]?.[0]?.idempotencyKey;
    expect(secondKey).toBe(firstKey);
    expect(composable.outcome.value?.kind).toBe("saved");
    expect(composable.dirty.value).toBe(false);

    wrapper.unmount();
  });

  it("fails closed on 403 permission denial without marking uncertain or mutating protected state", async () => {
    const initialForm = makeForm();
    vi.spyOn(ecrfFormsApi, "getForm").mockResolvedValue(initialForm);
    vi.spyOn(ecrfFormsApi, "saveValues").mockRejectedValueOnce(
      new ApiError("Forbidden: form is locked for your role", 403)
    );

    let composable!: ReturnType<typeof useEcrfForm>;
    const Harness = defineComponent({
      setup() {
        composable = useEcrfForm();
        return () => h("div");
      },
    });
    const wrapper = mount(Harness);

    await composable.load(initialForm.form_id);
    composable.entries["SYSBP"].text = "140";
    await composable.save("Unauthorized update attempt");
    expect(composable.outcome.value?.kind).toBe("failed");
    expect(composable.form.value?.version).toBe(4);
    expect(composable.dirty.value).toBe(true);

    wrapper.unmount();
  });

  it("renders the uncertain status strip with Verify status and Retry save controls in EcrfItemTable", async () => {
    const initialForm = makeForm();
    const savedForm = makeForm({
      version: 5,
      content_hash: "sha256:rev5",
      items: [
        {
          ...initialForm.items[0],
          value: { type: "quantity", value: 124, unit: "mmHg" },
          revision: 5,
        },
      ],
    });

    vi.spyOn(ecrfFormsApi, "getForm")
      .mockResolvedValueOnce(initialForm)
      .mockResolvedValueOnce(initialForm);
    vi.spyOn(ecrfFormsApi, "saveValues")
      .mockRejectedValueOnce(new ApiError("Offline", null))
      .mockResolvedValueOnce(makeSavedResponse(savedForm));

    let composable!: ReturnType<typeof useEcrfForm>;
    const Host = defineComponent({
      setup() {
        composable = useEcrfForm();
        const formState = reactive(composable);
        const sdv = reactive(
          useEcrfSdv({
            form: composable.form,
            items: composable.items,
            reload: composable.reload,
          })
        );
        const queries = reactive(useFormQueries());
        return () =>
          h(EcrfItemTable, {
            formState: formState as never,
            sdv: sdv as never,
            queries: queries as never,
            itemObservationLink: () => null,
          });
      },
    });

    const wrapper = mount(Host);
    await composable.load(initialForm.form_id);
    composable.entries["SYSBP"].text = "124";
    await composable.save("Clinical reassessment entry");
    await flushPromises();

    const strip = wrapper.find('[data-testid="ecrf-save-uncertain-strip"]');
    expect(strip.exists()).toBe(true);
    expect(strip.text()).toContain("Save status unconfirmed");
    expect(strip.text()).toContain("America/New_York");

    const verifyBtn = strip.find(".save-indicator__verify-btn");
    const retryBtn = strip.find(".save-indicator__retry-btn");
    expect(verifyBtn.exists()).toBe(true);
    expect(retryBtn.exists()).toBe(true);

    await verifyBtn.trigger("click");
    await flushPromises();
    expect(composable.outcome.value?.kind).toBe("uncertain");

    await retryBtn.trigger("click");
    await flushPromises();
    expect(composable.outcome.value?.kind).toBe("saved");
    expect(
      wrapper.find('[data-testid="ecrf-save-uncertain-strip"]').exists()
    ).toBe(false);

    wrapper.unmount();
  });
});
