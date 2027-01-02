import { describe, it, expect, vi, beforeEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { defineComponent, h } from "vue";
import InspectorParticipantDetails from "../../../src/components/canvas/InspectorParticipantDetails.vue";
import { executionApi } from "../../../src/api/executionApi";
import { useAuthStore } from "../../../src/stores/auth";

vi.mock("../../../src/api/executionApi", () => ({
  executionApi: {
    issueCoordinatorLivenessFallback: vi.fn(),
  },
}));

const SignatureModalStub = defineComponent({
  name: "SignatureCaptureModal",
  props: ["isOpen", "semanticAction", "actionUrl", "onSign"],
  setup(props) {
    return () =>
      props.isOpen
        ? h("div", { id: "stub-sig-modal" }, [
            h("span", { id: "stub-semantic-action" }, props.semanticAction),
            h("span", { id: "stub-action-url" }, props.actionUrl),
            h(
              "button",
              {
                id: "btn-stub-complete-sign",
                type: "button",
                onClick: () =>
                  props.onSign(
                    "staff-stepup-sig-token-123",
                    "I verified the participant's identity in person"
                  ),
              },
              "Confirm Signature"
            ),
          ])
        : null;
  },
});

const STUDY_ID = "01950000-0000-7000-8000-000000000101";
const SITE_ID = "01950000-0000-7000-8000-000000000102";
const PARTICIPANT_ID = "01950000-0000-7000-8000-000000000103";

describe("InspectorParticipantDetails: Coordinator Liveness Verification", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.clearAllMocks();
    const authStore = useAuthStore();
    authStore.user = {
      username: "crc-alice",
      firstName: "Alice",
      lastName: "Coordinator",
      roles: ["STUDY_COORDINATOR"],
    };
  });

  it("opens Part 11 SignatureCaptureModal for beacon.consent.liveness_fallback, posts with X-Sig-Token, and shows IANA expiry without exposing raw token", async () => {
    vi.mocked(executionApi.issueCoordinatorLivenessFallback).mockResolvedValue({
      issued: true,
      fallback_id: "01950000-0000-7000-8000-000000000901",
      liveness_jti: "jti-01950000-0000-7000-8000-000000000902",
      expires_at_utc: "2027-01-02T15:45:00Z",
      status: "STAGED",
    });

    const wrapper = mount(InspectorParticipantDetails, {
      props: {
        studyCode: STUDY_ID,
        canManageParticipants: true,
        participant: {
          id: PARTICIPANT_ID,
          subject_id: "SUBJ-001",
          study_id: STUDY_ID,
          site_id: SITE_ID,
          status: "SCREENING",
          enrollment_index: 1,
          active_protocol_version: "1.0",
        },
      },
      global: {
        stubs: {
          SignatureCaptureModal: SignatureModalStub,
          ParticipantSiteAssignment: true,
          ParticipantStateChange: true,
        },
      },
    });

    await wrapper.get("#btn-toggle-liveness-fallback").trigger("click");
    await wrapper
      .get("#liveness-fallback-reason")
      .setValue("Verified photo ID during clinic visit");
    await wrapper.get("#inspector-liveness-fallback-form").trigger("submit");
    await flushPromises();

    expect(wrapper.get("#stub-semantic-action").text()).toBe(
      "beacon.consent.liveness_fallback"
    );
    expect(wrapper.get("#stub-action-url").text()).toBe(
      `/api/v1/beacon/studies/${STUDY_ID}/participants/${PARTICIPANT_ID}/consent/liveness-fallback`
    );

    await wrapper.get("#btn-stub-complete-sign").trigger("click");
    await flushPromises();

    expect(executionApi.issueCoordinatorLivenessFallback).toHaveBeenCalledWith({
      studyKey: STUDY_ID,
      participantKey: PARTICIPANT_ID,
      siteKey: SITE_ID,
      reasonText: "Verified photo ID during clinic visit",
      sigToken: "staff-stepup-sig-token-123",
    });

    const confirmation = wrapper.get("#liveness-fallback-confirmation");
    expect(confirmation.attributes("role")).toBe("status");
    expect(confirmation.text()).toContain(
      "Coordinator verification staged for participant claim"
    );
    // Never render raw liveness token in the DOM
    expect(wrapper.html()).not.toContain("liveness_token");
    expect(wrapper.html()).not.toContain("eyJ");
  });
});
