import { describe, it, expect, beforeEach, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { hasRegisteredUnsavedDrafts } from "ui/composables";
import ConfirmationDialogHost from "@/components/ConfirmationDialogHost.vue";
import ObservationView from "@/views/ObservationView.vue";
import { ApiError } from "@/api/client";
import { kernelApi } from "@/api/kernelApi";
import { useAuthStore } from "@/stores/auth";
import { useConfirmStore } from "@/stores/confirm";

const OBSERVATION = "observation:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d70";
const ENROLLMENT = "enrollment:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d71";

type ObservationResponse = Awaited<ReturnType<typeof kernelApi.getObservation>>;

function mmhg(value: number): ObservationResponse["value"] {
  return { type: "quantity", value, unit: "mm[Hg]", comparator: null };
}

function observation(
  overrides: Partial<ObservationResponse> = {}
): ObservationResponse {
  return {
    ref: `${OBSERVATION}@1`,
    enrollment_ref: ENROLLMENT,
    concept: "concept:systolic@1",
    value: mmhg(182),
    observed_at: "2026-10-15T09:00:00Z",
    version: 1,
    locks: [],
    revisions: [
      {
        number: 1,
        value: mmhg(182),
        reason_for_change: "Initial entry",
        recorded_by: "crc@site.test",
        recorded_at: "2026-10-15T09:05:00Z",
        recorded_until: null,
      },
    ],
    assertions: [],
    audit: [],
    ...overrides,
  };
}

async function mountView() {
  const wrapper = mount(ObservationView, {
    props: { observationRef: OBSERVATION },
    attachTo: document.body,
  });
  await flushPromises();
  return wrapper;
}

async function correctTo(
  wrapper: Awaited<ReturnType<typeof mountView>>,
  value: string,
  reason = "Transcription error"
) {
  await wrapper.find("#observation-new-value").setValue(value);
  await wrapper.find("form.observation-correction").trigger("submit");
  await wrapper
    .find("#observation-change-reason-select")
    .setValue("Typographical Error");
  await wrapper.find("#observation-change-reason-text").setValue(reason);
  await wrapper.find("#observation-btn-save-change").trigger("click");
  await flushPromises();
}

describe("ObservationView (ADR-2620)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.restoreAllMocks();
  });

  it("shows the saved state only after the kernel commits, then the reloaded audit trail", async () => {
    const corrected = observation({
      ref: `${OBSERVATION}@2`,
      value: mmhg(128),
      version: 2,
      audit: [
        {
          sequence: 7,
          recorded_at: "2026-10-15T09:10:00Z",
          actor_id: "crc@site.test",
          action: "Updated",
          subject: "Observation",
          version: 2,
          reason_for_change: "Typographical Error: Transcription error",
        },
      ],
    });
    vi.spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(observation())
      .mockResolvedValueOnce(corrected);
    let commit!: (value: unknown) => void;
    const correct = vi
      .spyOn(kernelApi, "correctObservation")
      .mockImplementation(
        () => new Promise((resolve) => (commit = resolve)) as never
      );
    const wrapper = await mountView();

    await wrapper.find("#observation-new-value").setValue("128");
    await wrapper.find("form.observation-correction").trigger("submit");
    await wrapper
      .find("#observation-change-reason-select")
      .setValue("Typographical Error");
    await wrapper
      .find("#observation-change-reason-text")
      .setValue("Transcription error");
    await wrapper.find("#observation-btn-save-change").trigger("click");
    await flushPromises();

    // Waiting on the kernel: nothing is reported saved and the shown value is still the kernel's.
    expect(wrapper.find("[data-testid=observation-outcome]").exists()).toBe(
      false
    );
    expect(wrapper.find("[data-testid=observation-value]").text()).toBe(
      "182 mm[Hg]"
    );
    expect(wrapper.find("#observation-save").text()).toBe("Saving…");
    expect(correct).toHaveBeenCalledWith(
      expect.objectContaining({
        observationRef: `${OBSERVATION}@1`,
        enrollmentRef: ENROLLMENT,
        value: {
          type: "quantity",
          value: "128",
          unit: "mm[Hg]",
          comparator: null,
        },
        expectedVersion: 1,
        reason: "Typographical Error: Transcription error",
      })
    );

    commit({
      ref: `${OBSERVATION}@2`,
      value: mmhg(128),
      version: 2,
      revision: 2,
    });
    await flushPromises();

    expect(wrapper.find("[data-testid=observation-outcome]").text()).toContain(
      "Correction saved"
    );
    expect(wrapper.find("[data-testid=observation-value]").text()).toBe(
      "128 mm[Hg]"
    );
    expect(wrapper.find("[data-testid=observation-audit]").text()).toContain(
      "Typographical Error: Transcription error"
    );
    wrapper.unmount();
  });

  it("reloads and asks again when the version is stale", async () => {
    const newer = observation({
      ref: `${OBSERVATION}@2`,
      value: mmhg(130),
      version: 2,
    });
    const get = vi
      .spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(observation())
      .mockResolvedValueOnce(newer);
    vi.spyOn(kernelApi, "correctObservation").mockRejectedValueOnce(
      new ApiError("stale", 409)
    );
    const wrapper = await mountView();

    await correctTo(wrapper, "128");

    expect(get).toHaveBeenCalledTimes(2);
    expect(wrapper.find("[data-testid=observation-outcome]").text()).toContain(
      "changed this value after you opened it"
    );
    expect(wrapper.find("[data-testid=observation-value]").text()).toBe(
      "130 mm[Hg]"
    );
    wrapper.unmount();
  });

  it("reports a locked observation and offers no correction", async () => {
    const lockedView = observation({
      locks: [
        {
          lock_id: "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d72",
          kind: "Locked",
          scope: "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d73",
          attestation_id: "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d74",
          locked_at: "2026-10-15T10:00:00Z",
          locked_by: "dm@sponsor.test",
          reason_for_change: "Data review complete",
          masked: false,
        },
      ],
    });
    vi.spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(observation())
      .mockResolvedValueOnce(lockedView);
    vi.spyOn(kernelApi, "correctObservation").mockRejectedValueOnce(
      new ApiError("locked", 423)
    );
    const wrapper = await mountView();

    await correctTo(wrapper, "128");

    expect(wrapper.find("[data-testid=observation-outcome]").text()).toContain(
      "locked"
    );
    expect(wrapper.find("[data-testid=observation-status]").text()).toContain(
      "Locked at study level by dm@sponsor.test"
    );
    expect(wrapper.find("form.observation-correction").exists()).toBe(false);
    wrapper.unmount();
  });

  it("retries a failed request with the same idempotency key", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    const correct = vi
      .spyOn(kernelApi, "correctObservation")
      .mockRejectedValueOnce(new TypeError("Failed to fetch"))
      .mockRejectedValueOnce(new TypeError("Failed to fetch"));
    const wrapper = await mountView();

    await correctTo(wrapper, "128");
    expect(wrapper.find("[data-testid=observation-outcome]").text()).toContain(
      "Failed to fetch"
    );
    await correctTo(wrapper, "128");

    const keys = correct.mock.calls.map(([c]) => c.idempotencyKey);
    expect(keys[0]).toBe(keys[1]);
    wrapper.unmount();
  });

  it("does not offer to save an unchanged or empty value", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    const wrapper = await mountView();

    await wrapper.find("#observation-new-value").setValue("182");
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();
    await wrapper.find("#observation-new-value").setValue("182.0");
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();
    await wrapper.find("#observation-new-value").setValue("  ");
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();
    wrapper.unmount();
  });

  it("keeps the unit and refuses text that is not a quantity (ADR-2623)", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    const wrapper = await mountView();

    expect(wrapper.find("[data-testid=observation-unit]").text()).toBe(
      "mm[Hg]"
    );
    await wrapper.find("#observation-new-value").setValue("high");
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();
    expect(wrapper.find("#observation-new-value-hint").text()).toContain(
      "Enter a number in mm[Hg]"
    );
    await wrapper.find("#observation-new-value").setValue("<90");
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeUndefined();
    wrapper.unmount();
  });

  it("displays the clinical concept and one-click return navigation when embedded in Clinical Canvas", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    const zoomSpy = vi.spyOn(kernelApi, "getZoomPath");
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push("/studies/CAD-101");
    await router.isReady();

    const wrapper = mount(ObservationView, {
      props: {
        observationRef: OBSERVATION,
        embedded: true,
        returnTo: "/studies/CAD-101?stage=conduct&participant=participant:p-1",
        returnLabel: "Back to 017-0001",
      },
      global: { plugins: [router] },
      attachTo: document.body,
    });
    await flushPromises();

    expect(wrapper.find("[data-testid=observation-concept]").text()).toBe(
      "concept:systolic@1"
    );
    const backLink = wrapper.find("#observation-back");
    expect(backLink.exists()).toBe(true);
    expect(backLink.text()).toBe("Back to 017-0001");
    expect(backLink.attributes("href")).toBe(
      "/studies/CAD-101?stage=conduct&participant=participant:p-1"
    );
    expect(zoomSpy).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("resolves study lineage via studyStep.ref + kernelApi.getNode and redirects authorized standalone observation links into Clinical Canvas", async () => {
    const studyRef = "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80";
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
      {
        level: "study",
        ref: studyRef,
        label: "CAD-101 — Phase II Hypertension Study",
        mask: null,
      },
      {
        level: "study_site",
        ref: "study_site:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d81",
        label: "017",
        mask: null,
      },
      {
        level: "enrollment",
        ref: ENROLLMENT,
        label: "017-0001",
        mask: null,
      },
    ]);
    vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: studyRef,
      kind: "study",
      title: "Phase II Hypertension Study",
      code: "CAD-101",
      status: "Active",
      mask: null,
    });

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div id='canvas-stub'>Canvas</div>" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push(`/observations/${OBSERVATION}`);
    await router.isReady();

    const wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    expect(kernelApi.getZoomPath).toHaveBeenCalledWith(ENROLLMENT);
    expect(kernelApi.getNode).toHaveBeenCalledWith(studyRef);
    expect(router.currentRoute.value.name).toBe("study");
    expect(router.currentRoute.value.params.studyCode).toBe("CAD-101");
    expect(router.currentRoute.value.query).toEqual({
      stage: "conduct",
      site: "017",
      participant: "017-0001",
      observation: OBSERVATION,
    });
    wrapper.unmount();
  });

  it("keeps standalone observation view when scope lineage is masked for the caller", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
      {
        level: "study",
        ref: null,
        label: null,
        mask: "NotPermitted",
      },
    ]);

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div />" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push(`/observations/${OBSERVATION}`);
    await router.isReady();

    const wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    expect(router.currentRoute.value.name).toBe("observation");
    expect(wrapper.find("[data-testid=observation-concept]").text()).toBe(
      "concept:systolic@1"
    );
    wrapper.unmount();
  });

  it("wraps the six-column revisions and audit trail tables in keyboard-focusable horizontal scroll regions", async () => {
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(
      observation({
        audit: [
          {
            sequence: 1,
            recorded_at: "2026-10-15T09:05:00Z",
            actor_id: "crc@site.test",
            action: "Recorded",
            subject: "Observation",
            version: 1,
            reason_for_change: "Initial entry",
          },
        ],
      })
    );
    const wrapper = await mountView();

    const revisionsScroll = wrapper.find(
      '[data-testid="observation-revisions-scroll"]'
    );
    expect(revisionsScroll.exists()).toBe(true);
    expect(revisionsScroll.attributes("role")).toBe("region");
    expect(revisionsScroll.attributes("tabindex")).toBe("0");
    expect(revisionsScroll.attributes("aria-label")).toBe(
      "Observation revisions"
    );

    const auditScroll = wrapper.find(
      '[data-testid="observation-audit-scroll"]'
    );
    expect(auditScroll.exists()).toBe(true);
    expect(auditScroll.attributes("role")).toBe("region");
    expect(auditScroll.attributes("tabindex")).toBe("0");
    expect(auditScroll.attributes("aria-label")).toBe(
      "Observation audit trail"
    );

    await expect(wrapper.element).toBeAccessible();
    wrapper.unmount();
  });

  it("resolves bare <uuid>@<version> concept references and person locked_by references to human titles and collapses load diagnostics", async () => {
    const bareConcept = "0192f3c4-5e6a-7b8c-9d0e-00000000c010@1";
    const dmPersonRef = "person:0192f3c4-5e6a-7b8c-9d0e-00000000d010";
    vi.spyOn(kernelApi, "getObservation")
      .mockRejectedValueOnce(new ApiError("Upstream gateway timeout", 504))
      .mockResolvedValueOnce(
        observation({
          concept: bareConcept,
          locks: [
            {
              lock_id: "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d72",
              kind: "Frozen",
              scope: `collection_instance:0192f3c4-5e6a-7b8c-9d0e-00000000f010`,
              attestation_id: "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d74",
              locked_at: "2026-10-15T10:00:00Z",
              locked_by: dmPersonRef,
              reason_for_change: "Interim review cut",
              masked: false,
            },
          ],
        })
      );
    vi.spyOn(kernelApi, "getNode").mockImplementation(async (ref: string) => {
      if (ref === `concept:${bareConcept}`) {
        return {
          ref,
          kind: "concept",
          code: "SYSBP",
          title: "Systolic Blood Pressure",
          status: "Active",
          mask: null,
        };
      }
      if (ref === dmPersonRef) {
        return {
          ref,
          kind: "person",
          code: "DM-01",
          title: "DM-01",
          status: "Active",
          mask: null,
        };
      }
      return {
        ref,
        kind: "study",
        code: "CAD-101",
        title: "CAD-101",
        status: "Active",
        mask: null,
      };
    });

    const failedWrapper = await mountView();
    const errorDisclosure = failedWrapper.find(
      '[role="alert"] details.support-details'
    );
    expect(errorDisclosure.exists()).toBe(true);
    expect(errorDisclosure.attributes("open")).toBeUndefined();
    expect(errorDisclosure.text()).toContain("Upstream gateway timeout");
    failedWrapper.unmount();

    const wrapper = await mountView();
    expect(wrapper.find("[data-testid=observation-concept]").text()).toContain(
      "SYSBP · Systolic Blood Pressure"
    );
    expect(wrapper.find("[data-testid=observation-status]").text()).toContain(
      "Frozen at form level by DM-01"
    );
    wrapper.unmount();
  });

  it("forwards form, item, stage, and section query parameters on Clinical Canvas redirects and standalone back links", async () => {
    const FORM_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000f001";
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
      {
        level: "study",
        ref: "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80",
        label: "Phase III Cardiology Study",
        mask: null,
      },
      {
        level: "study_site",
        ref: "study_site:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d81",
        label: "Boston Medical Center",
        mask: null,
      },
      {
        level: "enrollment",
        ref: ENROLLMENT,
        label: "017-0001",
        mask: null,
      },
    ]);
    vi.spyOn(kernelApi, "getNode").mockImplementation(async (nodeRef) => {
      if (nodeRef === "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80") {
        return {
          ref: nodeRef,
          kind: "study",
          code: "CAD-101",
          title: "Phase III Cardiology Study",
          status: "ACTIVE",
          mask: null,
        };
      }
      return {
        ref: nodeRef,
        kind: "study_site",
        code: "017",
        title: "Boston Medical Center",
        status: "ACTIVE",
        mask: null,
      };
    });

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div id='canvas-stub'>Canvas</div>" },
        },
        {
          path: "/ecrf",
          name: "ecrf",
          component: { template: "<div id='ecrf-stub'>eCRF</div>" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: {
        stage: "data",
        section: "queries",
        form: `collection_instance:${FORM_ID}`,
        item: "SYSBP",
      },
    });
    await router.isReady();

    const wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    expect(router.currentRoute.value.name).toBe("study");
    expect(router.currentRoute.value.params.studyCode).toBe("CAD-101");
    expect(router.currentRoute.value.query).toEqual({
      stage: "data",
      section: "queries",
      site: "017",
      participant: "017-0001",
      form: `collection_instance:${FORM_ID}`,
      item: "SYSBP",
      observation: OBSERVATION,
    });
    wrapper.unmount();

    // When opened from standalone /ecrf with an explicit returnTo, stays on ObservationView and links back with formId & itemId.
    const returnUrl = `/ecrf?studyId=CAD-101&formId=${FORM_ID}&itemId=SYSBP`;
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: {
        studyId: "CAD-101",
        form: `collection_instance:${FORM_ID}`,
        item: "SYSBP",
        returnTo: returnUrl,
        returnLabel: "Back to Vital Signs · WEEK2",
      },
    });
    const standaloneWrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    expect(router.currentRoute.value.name).toBe("observation");
    const backLink = standaloneWrapper.find("#observation-back");
    expect(backLink.exists()).toBe(true);
    expect(backLink.text()).toBe("Back to Vital Signs · WEEK2");
    expect(backLink.attributes("href")).toBe(returnUrl);
    standaloneWrapper.unmount();
  });

  it("populates studyStep.ref for ScopeLockControls authority checks and stays on standalone view when study has no canonical code", async () => {
    const STUDY_REF = "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80";
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    vi.spyOn(kernelApi, "getZoomPath").mockResolvedValue([
      {
        level: "study",
        ref: STUDY_REF,
        label: "Untitled Draft Study",
        mask: null,
      },
      {
        level: "enrollment",
        ref: ENROLLMENT,
        label: "017-0001",
        mask: null,
      },
    ]);
    vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: STUDY_REF,
      kind: "study",
      code: null,
      title: "Untitled Draft Study",
      status: "DRAFT",
      mask: null,
    });
    const canISpy = vi
      .spyOn(kernelApi, "canI")
      .mockImplementation(async (capability, resource) => ({
        capability,
        verb_class: "Execute",
        resource,
        permitted: false,
        reason: "no lock permission",
        explanation: {
          subject: resource,
          claim: "You may not manage locks on this study.",
          producer: "kernel.authorization",
          steps: [],
          conditions: [],
          next_actions: [],
        },
      }));

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div id='canvas-stub'>Canvas</div>" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push(`/observations/${OBSERVATION}`);
    await router.isReady();

    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Data Manager"];

    const wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    expect(router.currentRoute.value.name).toBe("observation");
    expect(canISpy).toHaveBeenCalledWith("lock.apply", STUDY_REF);
    expect(canISpy).toHaveBeenCalledWith("lock.release", STUDY_REF);
    wrapper.unmount();
  });

  it("tracks memory-only dirty state on changed or incomplete input without writing browser storage, and clears after commit", async () => {
    localStorage.clear();
    sessionStorage.clear();

    const corrected = observation({
      ref: `${OBSERVATION}@2`,
      value: mmhg(128),
      version: 2,
    });
    vi.spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(observation())
      .mockResolvedValueOnce(corrected);
    vi.spyOn(kernelApi, "correctObservation").mockResolvedValue({
      ref: `${OBSERVATION}@2`,
      enrollment_ref: ENROLLMENT,
      value: mmhg(128),
      version: 2,
      revision: 2,
    });

    const wrapper = await mountView();
    const input = wrapper.find("#observation-new-value");

    // Blank and equivalent values remain clean.
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(false);
    await input.setValue("   ");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(false);
    await input.setValue("182");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(false);
    await input.setValue("182.0");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(false);

    // Invalid/incomplete non-blank text is dirty, with zero browser storage keys.
    await input.setValue("not-a-number");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(true);
    expect(wrapper.emitted("dirty-change")?.at(-1)).toEqual([true]);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    expect(hasRegisteredUnsavedDrafts()).toBe(true);

    // Valid changed value remains dirty in memory only until committed.
    await input.setValue("128");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(true);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);

    await correctTo(wrapper, "128", "Source chart verification");
    expect((wrapper.vm as unknown as { dirty: boolean }).dirty).toBe(false);
    expect(wrapper.emitted("dirty-change")?.at(-1)).toEqual([false]);
    expect(hasRegisteredUnsavedDrafts()).toBe(false);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);

    wrapper.unmount();
  });

  it("guards dirty standalone exits, beforeunload, and sign-out via accessible modals while allowing query updates and session expiry", async () => {
    const FORM_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000f001";
    const SECOND_OBS = "observation:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d99";
    vi.spyOn(kernelApi, "getObservation").mockImplementation(async (refArg) =>
      observation({
        ref: `${String(refArg).split("@")[0]}@1`,
      })
    );
    const confirmSpy = vi.spyOn(window, "confirm").mockReturnValue(false);

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/ecrf",
          name: "ecrf",
          component: { template: "<div id='ecrf-dest'>eCRF</div>" },
        },
        {
          path: "/forbidden",
          name: "forbidden",
          component: { template: "<div id='forbidden-dest'>Forbidden</div>" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    const returnUrl = `/ecrf?studyId=CAD-101&formId=${FORM_ID}&itemId=SYSBP`;
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: {
        studyId: "CAD-101",
        form: `collection_instance:${FORM_ID}`,
        item: "SYSBP",
        returnTo: returnUrl,
      },
    });
    await router.isReady();

    const wrapper = mount(
      {
        components: { ConfirmationDialogHost },
        template: "<div><router-view /><ConfirmationDialogHost /></div>",
      },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    const confirmStore = useConfirmStore();
    const activeConfirmTitle = () =>
      (confirmStore.activeRequest as { title?: string } | null)?.title;
    const authStore = useAuthStore();

    await wrapper.find("#observation-new-value").setValue("134");
    await flushPromises();
    expect(hasRegisteredUnsavedDrafts()).toBe(true);

    // beforeunload is prevented while dirty.
    const unloadEvt = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(unloadEvt);
    expect(unloadEvt.defaultPrevented).toBe(true);

    // Query parameter updates on the same observationRef do not prompt.
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: {
        ...router.currentRoute.value.query,
        node: "concept:systolic@1",
      },
    });
    await flushPromises();
    expect(confirmStore.activeRequest).toBeNull();
    expect(confirmSpy).not.toHaveBeenCalled();

    // Clicking back opens accessible ConfirmationDialogHost (never window.confirm); cancel preserves input.
    await wrapper.find("#observation-back").trigger("click");
    await flushPromises();
    expect(confirmSpy).not.toHaveBeenCalled();
    expect(activeConfirmTitle()).toBe("Unsaved Observation Changes");
    const alertDialog = document.body.querySelector('[role="alertdialog"]');
    expect(alertDialog).not.toBeNull();
    await expect(alertDialog!).toBeAccessible();

    confirmStore.cancelConfirm();
    await flushPromises();
    expect(router.currentRoute.value.name).toBe("observation");
    expect(
      (wrapper.find("#observation-new-value").element as HTMLInputElement).value
    ).toBe("134");

    // Switching to another observationRef also prompts and cancels when rejected.
    const switchObsPromise = router.push({
      name: "observation",
      params: { observationRef: SECOND_OBS },
      query: { returnTo: returnUrl },
    });
    await flushPromises();
    expect(activeConfirmTitle()).toBe("Unsaved Observation Changes");
    confirmStore.cancelConfirm();
    await switchObsPromise.catch(() => {});
    await flushPromises();
    expect(router.currentRoute.value.params.observationRef).toBe(OBSERVATION);

    // Confirming discard clears memory state and navigates without duplicate prompts.
    await wrapper.find("#observation-back").trigger("click");
    await flushPromises();
    expect(activeConfirmTitle()).toBe("Unsaved Observation Changes");
    confirmStore.resolveConfirm();
    await flushPromises();
    expect(router.currentRoute.value.name).toBe("ecrf");
    expect(hasRegisteredUnsavedDrafts()).toBe(false);

    // Session expiry suppresses exit prompts automatically.
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: { returnTo: returnUrl },
    });
    await flushPromises();
    await wrapper.find("#observation-new-value").setValue("140");
    authStore.sessionExpired = true;
    const expiredUnload = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(expiredUnload);
    expect(expiredUnload.defaultPrevented).toBe(false);
    await router.push("/ecrf");
    await flushPromises();
    expect(confirmStore.activeRequest).toBeNull();
    expect(router.currentRoute.value.name).toBe("ecrf");

    // cadence:demo-reset clears unsaved text, and RBAC /forbidden redirects suppress prompts.
    authStore.sessionExpired = false;
    await router.push({
      name: "observation",
      params: { observationRef: OBSERVATION },
      query: { returnTo: returnUrl },
    });
    await flushPromises();
    await wrapper.find("#observation-new-value").setValue("145");
    expect(hasRegisteredUnsavedDrafts()).toBe(true);
    window.dispatchEvent(new CustomEvent("cadence:demo-reset"));
    await flushPromises();
    expect(
      (wrapper.find("#observation-new-value").element as HTMLInputElement).value
    ).toBe("");
    expect(hasRegisteredUnsavedDrafts()).toBe(false);

    await wrapper.find("#observation-new-value").setValue("150");
    await router.push("/forbidden");
    await flushPromises();
    expect(confirmStore.activeRequest).toBeNull();
    expect(router.currentRoute.value.name).toBe("forbidden");

    wrapper.unmount();
  });

  it("renders SDV badges, warns before superseding an active Verified revision (PRD-QRY-006), and shows open/answered query threads and workspace links", async () => {
    const FORM_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000f009";
    const VERIFIED_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000a101";
    const OPEN_Q_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000a102";
    const ANSWERED_Q_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000a103";
    const ANSWER_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000a104";
    const CLOSED_Q_ID = "0192f3c4-5e6a-7b8c-9d0e-00000000a105";

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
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
    await router.push("/studies/CAD-101?stage=conduct&site=017");
    await router.isReady();

    // 1. Unverified state: no warning, Unverified badge, empty open queries & assertions
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(observation());
    const unverifiedWrapper = mount(ObservationView, {
      props: {
        observationRef: OBSERVATION,
        studyCode: "CAD-101",
        embedded: true,
      },
      global: { plugins: [router] },
      attachTo: document.body,
    });
    await flushPromises();

    expect(
      unverifiedWrapper.find('[data-testid="observation-sdv-badge"]').text()
    ).toBe("Unverified");
    expect(
      unverifiedWrapper
        .find('[data-testid="observation-sdv-edit-warning"]')
        .exists()
    ).toBe(false);
    expect(
      unverifiedWrapper
        .find('[data-testid="observation-no-open-queries"]')
        .exists()
    ).toBe(true);
    expect(
      unverifiedWrapper
        .find('[data-testid="observation-no-assertions"]')
        .exists()
    ).toBe(true);
    unverifiedWrapper.unmount();

    // 2. Active Verified revision 1: Verified (rev 1) badge, pre-save inline warning + modal warning before saving, and form/queries links
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        form_ref: `collection_instance:${FORM_ID}`,
        item_id: "SYSBP",
        assertions: [
          {
            assertion_id: VERIFIED_ID,
            kind: "Verified",
            target: OBSERVATION,
            revision: 1,
            text: null,
            asserted_at: "2026-10-15T10:00:00Z",
            asserted_by: "cra@sponsor.test",
            reason_for_change: "Verified against nursing chart",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
        ],
      })
    );
    const correctSpy = vi.spyOn(kernelApi, "correctObservation");

    const verifiedWrapper = mount(ObservationView, {
      props: {
        observationRef: OBSERVATION,
        studyCode: "CAD-101",
        embedded: true,
      },
      global: { plugins: [router] },
      attachTo: document.body,
    });
    await flushPromises();

    expect(
      verifiedWrapper.find('[data-testid="observation-sdv-badge"]').text()
    ).toBe("Verified (rev 1)");
    expect(
      verifiedWrapper.find('[data-testid="observation-sdv"]').text()
    ).toContain("by cra@sponsor.test at 2026-10-15T10:00:00Z");

    const inlineWarning = verifiedWrapper.find(
      '[data-testid="observation-sdv-edit-warning"]'
    );
    expect(inlineWarning.exists()).toBe(true);
    expect(inlineWarning.attributes("role")).toBe("status");
    expect(inlineWarning.text()).toContain("Needs re-verification");
    expect(inlineWarning.text()).toContain("alerts the CRA");

    const openFormLink = verifiedWrapper.find("#observation-open-form");
    expect(openFormLink.exists()).toBe(true);
    expect(openFormLink.text()).toBe("Open form (SYSBP)");
    expect(openFormLink.attributes("href")).toBe(
      `/studies/CAD-101?stage=conduct&site=017&form=collection_instance:${FORM_ID}&item=SYSBP`
    );
    const openQueriesLink = verifiedWrapper.find("#observation-open-queries");
    expect(openQueriesLink.exists()).toBe(true);
    expect(openQueriesLink.attributes("href")).toBe(
      "/studies/CAD-101?stage=data&section=queries&site=017"
    );

    // Submitting correction opens ReasonForChangeModal with SDV warning BEFORE calling correctObservation
    await verifiedWrapper.find("#observation-new-value").setValue("176");
    await verifiedWrapper.find("form.observation-correction").trigger("submit");
    expect(correctSpy).not.toHaveBeenCalled();
    expect(document.body.textContent).toContain(
      "This value was source data verified at revision 1. Saving this correction supersedes the verified revision, marks the item as Needs re-verification, and sends a modification alert to the CRA."
    );
    await expect(verifiedWrapper.element).toBeAccessible();
    verifiedWrapper.unmount();

    // 3. Superseded Verified revision (rev 2 supersedes rev 1) + open, answered, and closed query threads
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        ref: `${OBSERVATION}@2`,
        value: mmhg(176),
        version: 2,
        form_ref: `collection_instance:${FORM_ID}`,
        item_id: "SYSBP",
        revisions: [
          {
            number: 1,
            value: mmhg(182),
            reason_for_change: "Initial entry",
            recorded_by: "crc@site.test",
            recorded_at: "2026-10-15T09:05:00Z",
            recorded_until: "2026-10-15T11:00:00Z",
          },
          {
            number: 2,
            value: mmhg(176),
            reason_for_change: "Corrected against triage vital sheet",
            recorded_by: "crc@site.test",
            recorded_at: "2026-10-15T11:00:00Z",
            recorded_until: null,
          },
        ],
        assertions: [
          {
            assertion_id: VERIFIED_ID,
            kind: "Verified",
            target: OBSERVATION,
            revision: 1,
            text: null,
            asserted_at: "2026-10-15T10:00:00Z",
            asserted_by: "cra@sponsor.test",
            reason_for_change: "Verified against nursing chart",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
          {
            assertion_id: OPEN_Q_ID,
            kind: "Queried",
            target: OBSERVATION,
            revision: 1,
            text: "Confirm resting cuff position.",
            asserted_at: "2026-10-15T10:15:00Z",
            asserted_by: "cra@sponsor.test",
            reason_for_change: "Manual monitor query",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
          {
            assertion_id: ANSWERED_Q_ID,
            kind: "Queried",
            target: OBSERVATION,
            revision: 2,
            text: "Confirm seated rest duration.",
            asserted_at: "2026-10-15T11:05:00Z",
            asserted_by: "dm@sponsor.test",
            reason_for_change: "Data review",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
          {
            assertion_id: ANSWER_ID,
            kind: "QueryAnswered",
            target: `assertion:${ANSWERED_Q_ID}`,
            revision: 2,
            text: "Patient rested 5 minutes seated.",
            asserted_at: "2026-10-15T11:20:00Z",
            asserted_by: "crc@site.test",
            reason_for_change: "Site response",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
          {
            assertion_id: CLOSED_Q_ID,
            kind: "Queried",
            target: OBSERVATION,
            revision: 1,
            text: "Duplicate earlier question.",
            asserted_at: "2026-10-15T09:30:00Z",
            asserted_by: "cra@sponsor.test",
            reason_for_change: "Raised in error",
            retracted_at: "2026-10-15T09:45:00Z",
            retracted_by: "cra@sponsor.test",
            masked: false,
          },
        ],
      })
    );

    const supersededWrapper = mount(ObservationView, {
      props: {
        observationRef: OBSERVATION,
        studyCode: "CAD-101",
        embedded: true,
      },
      global: { plugins: [router] },
      attachTo: document.body,
    });
    await flushPromises();

    expect(
      supersededWrapper.find('[data-testid="observation-sdv-badge"]').text()
    ).toBe("Needs re-verification");
    expect(
      supersededWrapper.find('[data-testid="observation-sdv"]').text()
    ).toContain("(verified at rev 1 by cra@sponsor.test)");
    expect(
      supersededWrapper
        .find('[data-testid="observation-sdv-edit-warning"]')
        .exists()
    ).toBe(false);

    const queryItems = supersededWrapper.findAll(
      '[data-testid="observation-queries"] > li'
    );
    expect(queryItems).toHaveLength(2);
    const openThread = supersededWrapper.find(
      `[data-testid="observation-query-${OPEN_Q_ID}"]`
    );
    expect(openThread.text()).toContain("Open");
    expect(openThread.text()).toContain("Value changed (now rev 2)");
    expect(openThread.text()).toContain("Confirm resting cuff position.");

    const answeredThread = supersededWrapper.find(
      `[data-testid="observation-query-${ANSWERED_Q_ID}"]`
    );
    expect(answeredThread.text()).toContain("Answered");
    expect(answeredThread.text()).toContain("Patient rested 5 minutes seated.");

    expect(
      supersededWrapper
        .find(`[data-testid="observation-query-${CLOSED_Q_ID}"]`)
        .exists()
    ).toBe(false);
    expect(
      supersededWrapper.find('[data-testid="observation-assertions"]').text()
    ).toContain("retracted 2026-10-15T09:45:00Z");

    await expect(supersededWrapper.element).toBeAccessible();
    supersededWrapper.unmount();
  });

  it("keeps dirty true while ReasonForChangeModal is open, ignores @version-only route updates, and suppresses slow zoom-path auto-redirect once the user starts typing", async () => {
    const studyRef = "study:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80";
    let resolveZoom!: (
      steps: Awaited<ReturnType<typeof kernelApi.getZoomPath>>
    ) => void;
    vi.spyOn(kernelApi, "getObservation").mockResolvedValue(observation());
    vi.spyOn(kernelApi, "getZoomPath").mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveZoom = resolve;
        })
    );
    vi.spyOn(kernelApi, "getNode").mockResolvedValue({
      ref: studyRef,
      kind: "study",
      title: "Phase II Hypertension Study",
      code: "CAD-101",
      status: "Active",
      mask: null,
    });

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: { template: "<div id='canvas-stub'>Canvas</div>" },
        },
        {
          path: "/ecrf",
          name: "ecrf",
          component: { template: "<div id='ecrf-stub'>eCRF</div>" },
        },
        {
          path: "/observations/:observationRef",
          name: "observation",
          component: ObservationView,
          props: true,
        },
      ],
    });
    await router.push(`/observations/${OBSERVATION}`);
    await router.isReady();

    const wrapper = mount(
      {
        components: { ConfirmationDialogHost },
        template: "<div><router-view /><ConfirmationDialogHost /></div>",
      },
      { global: { plugins: [router] }, attachTo: document.body }
    );
    await flushPromises();

    // User begins typing while getZoomPath is still in flight.
    await wrapper.find("#observation-new-value").setValue("136");
    await flushPromises();

    // Opening ReasonForChangeModal keeps dirty === true.
    await wrapper.find("form.observation-correction").trigger("submit");
    await flushPromises();
    const obsVm = wrapper.findComponent(ObservationView).vm as unknown as {
      dirty: boolean;
      discardCorrection: () => void;
    };
    expect(obsVm.dirty).toBe(true);

    // Resolving getZoomPath after edits began must not auto-redirect or discard input.
    resolveZoom([
      {
        level: "study",
        ref: studyRef,
        label: "CAD-101",
        mask: null,
      },
      {
        level: "study_site",
        ref: "study_site:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d81",
        label: "017",
        mask: null,
      },
      {
        level: "enrollment",
        ref: ENROLLMENT,
        label: "017-0001",
        mask: null,
      },
    ]);
    await flushPromises();
    expect(router.currentRoute.value.name).toBe("observation");
    expect(
      (wrapper.find("#observation-new-value").element as HTMLInputElement).value
    ).toBe("136");

    // @version-only route updates on the same observation NodeRef do not prompt.
    const confirmStore = useConfirmStore();
    await router.push(`/observations/${OBSERVATION}@1`);
    await flushPromises();
    expect(confirmStore.activeRequest).toBeNull();
    expect(router.currentRoute.value.params.observationRef).toBe(
      `${OBSERVATION}@1`
    );

    // discardCorrection() closes ReasonForChangeModal and resets newValue.
    obsVm.discardCorrection();
    await flushPromises();
    expect(obsVm.dirty).toBe(false);
    expect(
      (wrapper.find("#observation-new-value").element as HTMLInputElement).value
    ).toBe("");

    wrapper.unmount();
  });

  it("supports recording allowed missing reasons with optional detail (--REASND), excludes NotAsked from SDV states, and enforces 10-char change reasons", async () => {
    // 1. NotAsked observation displays 'No value' SDV badge even if legacy Verified assertions exist
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        value: { type: "missing", reason: "NotAsked" },
        assertions: [
          {
            assertion_id: "0192f3c4-5e6a-7b8c-9d0e-00000000a999",
            kind: "Verified",
            target: OBSERVATION,
            revision: 1,
            text: null,
            asserted_at: "2026-10-15T10:00:00Z",
            asserted_by: "cra@sponsor.test",
            reason_for_change: "Verified against chart",
            retracted_at: null,
            retracted_by: null,
            masked: false,
          },
        ],
      })
    );

    const notAskedWrapper = mount(ObservationView, {
      props: { observationRef: OBSERVATION, embedded: true },
      attachTo: document.body,
    });
    await flushPromises();
    expect(
      notAskedWrapper.find('[data-testid="observation-sdv-badge"]').text()
    ).toBe("No value");
    expect(
      notAskedWrapper
        .find('[data-testid="observation-sdv-edit-warning"]')
        .exists()
    ).toBe(false);
    notAskedWrapper.unmount();

    // 2. Correcting a committed quantity to a MissingValue with optional detail
    vi.spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(observation())
      .mockResolvedValueOnce(
        observation({
          ref: `${OBSERVATION}@2`,
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Arterial line removed prior to draw",
          },
          version: 2,
        })
      );
    const correctSpy = vi
      .spyOn(kernelApi, "correctObservation")
      .mockResolvedValueOnce({
        ref: `${OBSERVATION}@2`,
        enrollment_ref: ENROLLMENT,
        value: {
          type: "missing",
          reason: "NotDone",
          detail: "Arterial line removed prior to draw",
        },
        version: 2,
        revision: 2,
      });

    const wrapper = mount(ObservationView, {
      props: { observationRef: OBSERVATION, embedded: true },
      attachTo: document.body,
    });
    await flushPromises();

    const missingSelect = wrapper.find("#observation-missing-reason");
    expect(missingSelect.exists()).toBe(true);
    const optionValues = missingSelect
      .findAll("option")
      .map((o) => (o.element as HTMLOptionElement).value);
    expect(optionValues).toEqual([
      "",
      "NotDone",
      "Unknown",
      "AskedButUnknown",
      "NotApplicable",
    ]);

    // Typing a value then selecting a missing reason clears typed text and disables #observation-new-value
    await wrapper.find("#observation-new-value").setValue("135");
    await missingSelect.setValue("NotDone");
    expect(
      (wrapper.find("#observation-new-value").element as HTMLInputElement).value
    ).toBe("");
    expect(
      wrapper.find("#observation-new-value").attributes("disabled")
    ).toBeDefined();

    const detailInput = wrapper.find("#observation-missing-detail");
    expect(detailInput.exists()).toBe(true);
    await detailInput.setValue("  Arterial line removed prior to draw  ");

    await expect(wrapper.element).toBeAccessible();

    // Submit form -> ReasonForChangeModal opens -> <10-char Other reason is rejected -> >=10-char reason saves
    await wrapper.find("form.observation-correction").trigger("submit");
    await flushPromises();

    await wrapper.find("#observation-change-reason-select").setValue("Other");
    await wrapper.find("#observation-change-reason-text").setValue("  short  ");
    await wrapper.find("#observation-btn-save-change").trigger("click");
    await flushPromises();
    expect(correctSpy).not.toHaveBeenCalled();
    expect(wrapper.find("#observation-reason-error").text()).toContain(
      "Reason for change must be at least 10 characters"
    );

    await wrapper
      .find("#observation-change-reason-text")
      .setValue("Nursing flowsheet documented line removal");
    await wrapper.find("#observation-btn-save-change").trigger("click");
    await flushPromises();

    expect(correctSpy).toHaveBeenCalledTimes(1);
    expect(correctSpy.mock.calls[0][0]).toMatchObject({
      value: {
        type: "missing",
        reason: "NotDone",
        detail: "Arterial line removed prior to draw",
      },
      reason: "Nursing flowsheet documented line removal",
    });
    expect((missingSelect.element as HTMLSelectElement).value).toBe("");
    expect(wrapper.find("#observation-missing-detail").exists()).toBe(false);

    wrapper.unmount();
  });

  it("pre-populates and updates MissingValue.Detail when editing an already-missing observation", async () => {
    vi.spyOn(kernelApi, "getObservation")
      .mockResolvedValueOnce(
        observation({
          ref: `${OBSERVATION}@2`,
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Arterial line removed prior to draw",
          },
          version: 2,
        })
      )
      .mockResolvedValueOnce(
        observation({
          ref: `${OBSERVATION}@3`,
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Arterial line removed at 08:45 per nursing note",
          },
          version: 3,
        })
      );
    const correctSpy = vi
      .spyOn(kernelApi, "correctObservation")
      .mockResolvedValueOnce({
        ref: `${OBSERVATION}@3`,
        enrollment_ref: ENROLLMENT,
        value: {
          type: "missing",
          reason: "NotDone",
          detail: "Arterial line removed at 08:45 per nursing note",
        },
        version: 3,
        revision: 3,
      });

    const wrapper = mount(ObservationView, {
      props: { observationRef: OBSERVATION, embedded: true },
      attachTo: document.body,
    });
    await flushPromises();

    const missingSelect = wrapper.find("#observation-missing-reason");
    expect((missingSelect.element as HTMLSelectElement).value).toBe("");
    expect(wrapper.find("#observation-missing-detail").exists()).toBe(false);
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();

    // Selecting the committed missing reason pre-populates the existing detail and keeps Save disabled until changed
    await missingSelect.setValue("NotDone");
    const detailInput = wrapper.find("#observation-missing-detail");
    expect(detailInput.exists()).toBe(true);
    expect((detailInput.element as HTMLInputElement).value).toBe(
      "Arterial line removed prior to draw"
    );
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeDefined();

    // Editing the detail enables Save and persists the updated detail
    await detailInput.setValue(
      "  Arterial line removed at 08:45 per nursing note  "
    );
    expect(
      wrapper.find("#observation-save").attributes("disabled")
    ).toBeUndefined();

    await wrapper.find("form.observation-correction").trigger("submit");
    await flushPromises();

    await wrapper.find("#observation-change-reason-select").setValue("Other");
    await wrapper
      .find("#observation-change-reason-text")
      .setValue("Updated missing detail with exact line removal timestamp");
    await wrapper.find("#observation-btn-save-change").trigger("click");
    await flushPromises();

    expect(correctSpy).toHaveBeenCalledTimes(1);
    expect(correctSpy.mock.calls[0][0]).toMatchObject({
      value: {
        type: "missing",
        reason: "NotDone",
        detail: "Arterial line removed at 08:45 per nursing note",
      },
      reason: "Updated missing detail with exact line removal timestamp",
    });
    expect(wrapper.text()).toContain(
      "Not done: Arterial line removed at 08:45 per nursing note"
    );

    wrapper.unmount();
  });

  it("queries predecessor-only revision history when anchoring to an earlier revision (WORK-FEAT-758)", async () => {
    const rev1 = {
      number: 1,
      value: mmhg(182),
      reason_for_change: "Initial entry",
      recorded_by: "crc@site.test",
      recorded_at: "2026-10-15T09:05:00Z",
      recorded_until: "2026-10-15T09:10:00Z",
    };
    const rev2 = {
      number: 2,
      value: mmhg(140),
      reason_for_change: "Recheck 1",
      recorded_by: "crc@site.test",
      recorded_at: "2026-10-15T09:10:00Z",
      recorded_until: "2026-10-15T09:15:00Z",
      predecessor_revision_number: 1,
    };
    const rev3 = {
      number: 3,
      value: mmhg(128),
      reason_for_change: "Final verified reading",
      recorded_by: "crc@site.test",
      recorded_at: "2026-10-15T09:15:00Z",
      recorded_until: null,
      predecessor_revision_number: 2,
    };
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        ref: `${OBSERVATION}@3`,
        value: mmhg(128),
        version: 3,
        revisions: [rev1, rev2, rev3],
      })
    );
    const historySpy = vi
      .spyOn(kernelApi, "getObservationHistory")
      .mockResolvedValueOnce({
        ref: OBSERVATION,
        enrollment_ref: ENROLLMENT,
        current_version: 3,
        as_of_revision: 2,
        revisions: [rev1, { ...rev2, recorded_until: null }],
      });

    const wrapper = await mountView();
    const anchorSelect = wrapper.find(
      "[data-testid=observation-revision-anchor]"
    );
    expect(anchorSelect.exists()).toBe(true);

    await anchorSelect.setValue("2");
    await flushPromises();

    expect(historySpy).toHaveBeenCalledWith(`${OBSERVATION}@2`);
    expect(
      wrapper.find("[data-testid=observation-history-anchor-banner]").text()
    ).toContain("Viewing history as of revision 2");
    const revisionsTableText = wrapper
      .find("[data-testid=observation-revisions]")
      .text();
    expect(revisionsTableText).toContain("182 mm[Hg]");
    expect(revisionsTableText).toContain("140 mm[Hg]");
    expect(revisionsTableText).not.toContain("128 mm[Hg]");

    await wrapper
      .find("[data-testid=observation-revision-anchor-reset]")
      .trigger("click");
    await flushPromises();
    expect(
      wrapper.find("[data-testid=observation-history-anchor-banner]").exists()
    ).toBe(false);
    expect(
      wrapper.find("[data-testid=observation-revisions]").text()
    ).toContain("128 mm[Hg]");

    wrapper.unmount();
  });

  it("renders valueless observation group hierarchy and hides scalar correction form (WORK-FEAT-755)", async () => {
    const childObsRef = "observation:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d79";
    const participantRef = "participant:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d72";
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        is_group: true,
        value: { type: "missing", reason: "NotApplicable" },
      })
    );
    const membersSpy = vi
      .spyOn(kernelApi, "getObservationGroupMembers")
      .mockResolvedValueOnce({
        group_ref: OBSERVATION,
        members: [
          {
            ref: childObsRef,
            parent_group_ref: OBSERVATION,
            enrollment_ref: ENROLLMENT,
            participant_ref: participantRef,
            concept: "concept:systolic@1",
            value: mmhg(122),
            observed_at: "2026-10-15T09:00:00Z",
            version: 1,
            revision: 1,
            is_group: false,
            depth: 1,
          },
        ],
      });

    const wrapper = await mountView();
    expect(membersSpy).toHaveBeenCalledWith(OBSERVATION);
    expect(wrapper.find("[data-testid=observation-value]").text()).toContain(
      "Group container (valueless)"
    );
    expect(wrapper.find("form.observation-correction").exists()).toBe(false);
    const membersTable = wrapper.find(
      "[data-testid=observation-group-members]"
    );
    expect(membersTable.exists()).toBe(true);
    expect(membersTable.text()).toContain("122 mm[Hg]");

    wrapper.unmount();
  });

  it("renders linked clinical encounter summary and authoritative participant chip without raw UUIDs (WORK-FEAT-756)", async () => {
    const encounterRef = "encounter:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d80";
    const participantRef = "participant:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d81";
    vi.spyOn(kernelApi, "getObservation").mockResolvedValueOnce(
      observation({
        encounter_ref: encounterRef,
        encounter: {
          encounter_ref: encounterRef,
          participant_ref: participantRef,
          encounter_type: "Screening Visit",
          occurred_at: "2026-10-15T08:30:00Z",
        },
      })
    );

    const wrapper = await mountView();
    const encounterCell = wrapper.find("[data-testid=observation-encounter]");
    expect(encounterCell.exists()).toBe(true);
    expect(
      wrapper.find("[data-testid=observation-encounter-type]").text()
    ).toBe("Screening Visit");
    expect(encounterCell.text()).not.toContain(
      "0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d81"
    );

    wrapper.unmount();
  });
});
