import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { flushPromises, mount } from "@vue/test-utils";
import BlueprintCompilationsPanel from "../../src/components/blueprint/BlueprintCompilationsPanel.vue";
import BlueprintAmendmentImpactPanel from "../../src/components/blueprint/BlueprintAmendmentImpactPanel.vue";
import AtlasDocumentGovernancePanel from "../../src/components/clinical/AtlasDocumentGovernancePanel.vue";
import {
  blueprintApi,
  clearBlueprintQueryCache,
} from "../../src/composables/useBlueprintQueries";
import {
  atlasApi,
  clearAtlasQueryCache,
} from "../../src/composables/useAtlasQueries";
import { useAuthStore } from "../../src/stores/auth";

const TENANT_ID = "11111111-1111-4111-8111-111111111111";
const STUDY_ID = "22222222-2222-4222-8222-222222222222";
const SITE_ID = "33333333-3333-4333-8333-333333333333";

describe("Blueprint & Atlas Live Governance Panels", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    const authStore = useAuthStore();
    authStore.user = {
      id: "user-1",
      username: "sponsor_admin",
      email: "admin@cadence.test",
      firstName: "Sponsor",
      lastName: "Admin",
      tenantId: TENANT_ID,
    };
  });

  afterEach(() => {
    clearBlueprintQueryCache();
    clearAtlasQueryCache();
    vi.restoreAllMocks();
  });

  it("renders persisted Blueprint compilations and compiles a new snapshot", async () => {
    vi.spyOn(blueprintApi, "listCompilations").mockResolvedValue([
      {
        artifact_id: "art-1",
        protocol_version: "1.0",
        build_fingerprint: "build-fp-demo-0001",
        schedule_of_activities_count: 5,
        edit_check_count: 3,
        compiled_at_utc: "2026-12-01T12:00:00Z",
      },
    ] as never);
    const compileSpy = vi
      .spyOn(blueprintApi, "compileProtocol")
      .mockResolvedValue({
        artifact_id: "art-2",
        protocol_version: "1.1",
        build_fingerprint: "build-fp-demo-0002",
        schedule_of_activities_count: 3,
        edit_check_count: 1,
        compiled_at_utc: "2026-12-02T12:00:00Z",
      } as never);

    const wrapper = mount(BlueprintCompilationsPanel, {
      props: { studyKey: STUDY_ID },
    });
    await flushPromises();

    expect(wrapper.text()).toContain("1 Compiled Snapshot(s)");
    expect(wrapper.text()).toContain("v1.0");
    expect(wrapper.text()).toContain("build-fp-dem…");

    await wrapper.find("#btn-open-blueprint-compile").trigger("click");
    await wrapper.find("#blueprint-compile-version").setValue("1.1");
    await wrapper
      .find("#blueprint-compile-reason")
      .setValue("Verify protocol snapshot");
    await wrapper.find("#blueprint-compile-form").trigger("submit");
    await flushPromises();

    expect(compileSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        studyKey: STUDY_ID,
        tenantKey: TENANT_ID,
        protocolVersion: "1.1",
        reasonForChange: "Verify protocol snapshot",
      })
    );
  });

  it("renders Blueprint amendment impact dry-runs and submits new impact analysis", async () => {
    vi.spyOn(blueprintApi, "listAmendmentImpacts").mockResolvedValue([
      {
        assessment_id: "imp-1",
        baseline_version: "1.0",
        target_version: "2.0",
        affected_visits: ["Week 8"],
        affected_forms: ["ECG"],
        affected_participant_count: 12,
        preserves_prior_evidence: true,
        simulation_result_hash: "sha256:compared",
        evaluated_at_utc: "2026-12-01T12:00:00Z",
      },
    ] as never);
    const analyzeSpy = vi
      .spyOn(blueprintApi, "analyzeAmendmentImpact")
      .mockResolvedValue({
        assessment_id: "imp-2",
        baseline_version: "1.0",
        target_version: "2.1",
        affected_visits: ["Week 8"],
        affected_forms: ["ECG"],
        affected_participant_count: 14,
        preserves_prior_evidence: true,
        evaluated_at_utc: "2026-12-02T12:00:00Z",
      } as never);

    const wrapper = mount(BlueprintAmendmentImpactPanel, {
      props: { studyKey: STUDY_ID },
    });
    await flushPromises();

    expect(wrapper.text()).toContain("Evidence Preserved");
    expect(wrapper.text()).toContain("v1.0 → v2.0");

    await wrapper.find("#btn-open-blueprint-amendment-impact").trigger("click");
    await wrapper.find("#blueprint-impact-target-version").setValue("2.1");
    await wrapper
      .find("#blueprint-impact-reason")
      .setValue("Evaluate v2.1 safety visit");
    await wrapper.find("#blueprint-amendment-impact-form").trigger("submit");
    await flushPromises();

    expect(analyzeSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        studyKey: STUDY_ID,
        targetVersion: "2.1",
        reasonForChange: "Evaluate v2.1 safety visit",
      })
    );
  });

  it("never shows an amendment as safe when nothing was compared, and reads the newest assessment", async () => {
    // Oldest first, as the service lists them.
    vi.spyOn(blueprintApi, "listAmendmentImpacts").mockResolvedValue([
      {
        assessment_id: "imp-1",
        baseline_version: "1.0",
        target_version: "2.0",
        affected_visits: [],
        affected_forms: ["ECG"],
        affected_participant_count: 3,
        preserves_prior_evidence: false,
        simulation_result_hash: "sha256:compared",
        evidence_risk_reasons: ["collected_evidence_affected"],
        evaluated_at_utc: "2026-12-01T12:00:00Z",
      },
      {
        assessment_id: "imp-2",
        baseline_version: "2.0",
        target_version: "3.0",
        affected_visits: [],
        affected_forms: [],
        affected_participant_count: null,
        preserves_prior_evidence: true,
        simulation_result_hash: null,
        evaluated_at_utc: "2026-12-02T12:00:00Z",
      },
    ] as never);

    const wrapper = mount(BlueprintAmendmentImpactPanel, {
      props: { studyKey: STUDY_ID },
    });
    await flushPromises();

    const banner = wrapper.find("#blueprint-amendment-impact-banner").text();
    expect(banner).toContain("Evidence Not Assessed");
    expect(banner).toContain("v2.0 → v3.0");
    expect(banner).not.toContain("0 participant(s)");
    const rows = wrapper.findAll("#blueprint-amendment-impacts-table tbody tr");
    const unassessed = rows.find((row) => row.text().includes("v2.0 → v3.0"));
    expect(unassessed?.text()).toContain("Not assessed");
    expect(unassessed?.text()).not.toContain("Preserved");
    const atRisk = rows.find((row) => row.text().includes("v1.0 → v2.0"));
    expect(atRisk?.text()).toContain("collected data depends on the change");
  });

  it("renders Atlas essential documents, completeness banner, and Part 11 signature evidence", async () => {
    vi.spyOn(atlasApi, "listEssentialDocuments").mockResolvedValue([
      {
        document_id: "doc-1",
        tmf_zone_code: "05.02.02",
        title: "FDA Form 1572",
        version_index: 1,
        status: "APPROVED",
        filed_at_utc: "2026-12-01T10:00:00Z",
      },
    ] as never);
    vi.spyOn(atlasApi, "getDocumentCompleteness").mockResolvedValue({
      is_complete: false,
      present_count: 1,
      expected_count: 2,
      completeness_percentage: 50,
      missing_artifacts: ["05.02.03"],
      taxonomy_edition: "DIA v3.3.1",
    } as never);
    vi.spyOn(atlasApi, "getDocumentSignatureEvidence").mockResolvedValue({
      document_id: "doc-1",
      tmf_zone_code: "05.02.02",
      artifact_name: "FDA Form 1572",
      sha256_digest: "deadbeef1234",
      is_signed: true,
      signer: "Dr. Jane PI",
      signed_at_utc: "2026-12-01T10:00:00Z",
      signature_manifestation: "I approve this regulatory filing.",
    } as never);

    const wrapper = mount(AtlasDocumentGovernancePanel, {
      props: { studyKey: STUDY_ID, siteKey: SITE_ID },
    });
    await flushPromises();

    expect(wrapper.text()).toContain("1/2 Filed (50%)");
    expect(wrapper.text()).toContain("Missing artifacts: 05.02.03");
    expect(wrapper.text()).toContain("FDA Form 1572");

    await wrapper.find("#btn-atlas-sig-evidence-doc-1").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("deadbeef1234");
    expect(wrapper.text()).toContain("Dr. Jane PI");
  });
});
