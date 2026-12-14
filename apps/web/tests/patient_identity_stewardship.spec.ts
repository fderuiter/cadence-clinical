import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { VueQueryPlugin, QueryClient } from "@tanstack/vue-query";
import { defineComponent, ref } from "vue";
import {
  patientIdentityApi,
  type IdentifierTypePolicy,
  type PatientSearchResponse,
  type RegisteredPatientIdentity,
} from "../src/api/patientIdentityApi";
import { usePatientCandidateSearch } from "../src/composables/usePatientCandidateSearch";
import RegisterPatientDrawer from "../src/components/canvas/RegisterPatientDrawer.vue";

const samplePolicies: IdentifierTypePolicy[] = [
  {
    id: "11111111-1111-4111-8111-111111111111",
    tenant_id: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
    code: "MRN",
    display_name: "Medical Record Number",
    regex_pattern: "^[0-9]{6,10}$",
    check_digit_algorithm: "Luhn",
    uniqueness_scope: "Global",
    min_search_length: 3,
    is_required_for_registration: true,
    is_active: true,
  },
  {
    id: "22222222-2222-4222-8222-222222222222",
    tenant_id: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
    code: "SITE_NUM",
    display_name: "Site Chart Number",
    regex_pattern: "^[A-Z0-9-]+$",
    check_digit_algorithm: "None",
    uniqueness_scope: "Location",
    min_search_length: 3,
    is_required_for_registration: false,
    is_active: true,
  },
];

describe("usePatientCandidateSearch", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("skips queries shorter than minLength and returns deduplicated candidates when matched", async () => {
    const searchSpy = vi
      .spyOn(patientIdentityApi, "searchPatients")
      .mockResolvedValue({
        items: [
          {
            participant_id: "33333333-3333-4333-8333-333333333333",
            participant_ref: "participant:33333333-3333-4333-8333-333333333333",
            display_name: "Ada Lovelace",
            preferred_identifier: {
              identifier_id: "44444444-4444-4444-8444-444444444444",
              identifier_type_id: samplePolicies[0].id,
              identifier_type_code: "MRN",
              identifier_type_name: "Medical Record Number",
              location_id: null,
              is_preferred: true,
              value: "79927398713",
            },
            active_identifier_count: 2,
          },
        ],
        total_distinct_patients: 1,
        limit: 10,
        identity_revealed: true,
      } satisfies PatientSearchResponse);

    const Harness = defineComponent({
      setup() {
        const query = ref("");
        const state = usePatientCandidateSearch(query, {
          debounceMs: 100,
          minLength: 2,
          limit: 10,
        });
        return { query, ...state };
      },
      template: "<div />",
    });

    const wrapper = mount(Harness);
    wrapper.vm.query = "A";
    await vi.advanceTimersByTimeAsync(150);
    expect(searchSpy).not.toHaveBeenCalled();

    wrapper.vm.query = "Ada";
    await vi.advanceTimersByTimeAsync(150);
    await flushPromises();

    expect(searchSpy).toHaveBeenCalledTimes(1);
    expect(wrapper.vm.candidates).toHaveLength(1);
    expect(wrapper.vm.totalDistinctPatients).toBe(1);
    expect(wrapper.vm.identityRevealed).toBe(true);
    expect(wrapper.vm.isUnauthorized).toBe(false);
    wrapper.unmount();
  });

  it("handles 403 unauthorized search with zero data and zero count", async () => {
    vi.spyOn(patientIdentityApi, "searchPatients").mockRejectedValue(
      Object.assign(new Error("Forbidden"), { status: 403 })
    );

    const Harness = defineComponent({
      setup() {
        const query = ref("");
        const state = usePatientCandidateSearch(query, {
          debounceMs: 50,
          minLength: 2,
        });
        return { query, ...state };
      },
      template: "<div />",
    });

    const wrapper = mount(Harness);
    wrapper.vm.query = "Ada";
    await vi.advanceTimersByTimeAsync(100);
    await flushPromises();

    expect(wrapper.vm.isUnauthorized).toBe(true);
    expect(wrapper.vm.candidates).toEqual([]);
    expect(wrapper.vm.totalDistinctPatients).toBe(0);
    wrapper.unmount();
  });
});

describe("RegisterPatientDrawer", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  function mountDrawer(props: { open: boolean; canRegister?: boolean }) {
    const queryClient = new QueryClient({
      defaultOptions: {
        queries: { retry: false },
        mutations: { retry: false },
      },
    });
    return mount(RegisterPatientDrawer, {
      props: {
        ...props,
        teleport: false,
      },
      global: {
        plugins: [[VueQueryPlugin, { queryClient }]],
      },
    });
  }

  it("loads identifier policies, validates format, and submits patient registration", async () => {
    vi.spyOn(patientIdentityApi, "listIdentifierTypes").mockResolvedValue(
      samplePolicies
    );
    const registerSpy = vi
      .spyOn(patientIdentityApi, "registerPatient")
      .mockResolvedValue({
        participant_id: "55555555-5555-4555-8555-555555555555",
        preferred_identifier_id: "66666666-6666-4666-8666-666666666666",
        identifiers: [
          {
            identifier_id: "66666666-6666-4666-8666-666666666666",
            identifier_type_id: samplePolicies[0].id,
            identifier_type_code: "MRN",
            location_id: null,
            is_preferred: true,
            is_voided: false,
          },
        ],
      } satisfies RegisteredPatientIdentity);

    const wrapper = mountDrawer({ open: true, canRegister: true });
    await flushPromises();

    await wrapper.find("#patient-given-name").setValue("Grace");
    await wrapper.find("#patient-family-name").setValue("Hopper");
    await wrapper.find("#patient-id-value-0").setValue("NOT-DIGITS");
    await wrapper.find("#register-patient-form").trigger("submit");
    await flushPromises();

    expect(registerSpy).not.toHaveBeenCalled();

    await wrapper.find("#patient-id-value-0").setValue("7992739871");
    await wrapper.find("#register-patient-form").trigger("submit");
    await flushPromises();

    expect(registerSpy).toHaveBeenCalledTimes(1);
    const [payload] = registerSpy.mock.calls[0];
    expect(payload.given_name).toBe("Grace");
    expect(payload.family_name).toBe("Hopper");
    expect(payload.identifiers[0].identifier_type_id).toBe(
      samplePolicies[0].id
    );
    expect(payload.identifiers[0].is_preferred).toBe(true);
    expect(wrapper.emitted("registered")).toHaveLength(1);
    wrapper.unmount();
  });

  it("displays governance restriction and blocks submission when canRegister is false", async () => {
    vi.spyOn(patientIdentityApi, "listIdentifierTypes").mockResolvedValue(
      samplePolicies
    );
    const registerSpy = vi.spyOn(patientIdentityApi, "registerPatient");

    const wrapper = mountDrawer({ open: true, canRegister: false });
    await flushPromises();

    expect(wrapper.find("#register-patient-governance-banner").exists()).toBe(
      true
    );
    expect(
      (wrapper.find("#register-patient-submit").element as HTMLButtonElement)
        .disabled
    ).toBe(true);
    await wrapper.find("#register-patient-form").trigger("submit");
    await flushPromises();
    expect(registerSpy).not.toHaveBeenCalled();
    wrapper.unmount();
  });
});
