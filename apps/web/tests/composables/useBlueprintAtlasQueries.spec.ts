import { afterEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h } from "vue";
import { mount } from "@vue/test-utils";
import {
  BLUEPRINT_QUERY_KEY_PREFIX,
  blueprintApi,
  blueprintQueryClient,
  clearBlueprintQueryCache,
  useCompileProtocolMutation,
} from "../../src/composables/useBlueprintQueries";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasApi,
  atlasQueryClient,
  clearAtlasQueryCache,
  useCertifySiteGreenlightMutation,
  useFileEssentialDocumentMutation,
} from "../../src/composables/useAtlasQueries";
import {
  notifySessionCacheCleared,
  runLogoutCleanups,
} from "../../src/auth/sessionCoordinator.js";

const TENANT_ID = "11111111-1111-4111-8111-111111111111";
const STUDY_ID = "22222222-2222-4222-8222-222222222222";
const SITE_ID = "33333333-3333-4333-8333-333333333333";

function mountComposable<T>(factory: () => T): T {
  let result!: T;
  const Wrapper = defineComponent({
    setup() {
      result = factory();
      return () => h("div");
    },
  });
  mount(Wrapper);
  return result;
}

describe("Blueprint & Atlas TanStack Query composables", () => {
  afterEach(() => {
    clearBlueprintQueryCache();
    clearAtlasQueryCache();
    vi.restoreAllMocks();
  });

  it("clears both blueprintQueryClient and atlasQueryClient caches on logout cleanup", async () => {
    blueprintQueryClient.setQueryData(
      [BLUEPRINT_QUERY_KEY_PREFIX, "compilations", STUDY_ID, ""],
      [{ artifact_id: "art-1" }]
    );
    atlasQueryClient.setQueryData(
      [ATLAS_QUERY_KEY_PREFIX, "greenlight", STUDY_ID, SITE_ID],
      { is_greenlit: true }
    );

    expect(
      blueprintQueryClient.getQueryData([
        BLUEPRINT_QUERY_KEY_PREFIX,
        "compilations",
        STUDY_ID,
        "",
      ])
    ).toBeDefined();
    expect(
      atlasQueryClient.getQueryData([
        ATLAS_QUERY_KEY_PREFIX,
        "greenlight",
        STUDY_ID,
        SITE_ID,
      ])
    ).toBeDefined();

    await runLogoutCleanups();
    notifySessionCacheCleared();

    expect(
      blueprintQueryClient.getQueryData([
        BLUEPRINT_QUERY_KEY_PREFIX,
        "compilations",
        STUDY_ID,
        "",
      ])
    ).toBeUndefined();
    expect(
      atlasQueryClient.getQueryData([
        ATLAS_QUERY_KEY_PREFIX,
        "greenlight",
        STUDY_ID,
        SITE_ID,
      ])
    ).toBeUndefined();
  });

  it("invalidates both greenlight and compliance queries when greenlight certification succeeds", async () => {
    vi.spyOn(atlasApi, "certifySiteGreenlight").mockResolvedValue({
      greenlight_record_id: "gl-1",
      is_greenlit: true,
      status: "CERTIFIED",
    } as never);
    const invalidateSpy = vi.spyOn(atlasQueryClient, "invalidateQueries");

    const mutation = mountComposable(() => useCertifySiteGreenlightMutation());
    await mutation.mutateAsync({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      countryCode: "US",
      regulatoryApproved: true,
      contractExecuted: true,
      essentialDocumentsFiled: true,
      staffDelegated: true,
      trainingComplete: true,
      supplyReady: true,
      reasonForChange: "Certify greenlight",
      expectedReadinessRevision: "v1-rev-ready",
      sigToken: "sig-tok-1",
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "greenlight", STUDY_ID, SITE_ID],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
    });
  });

  it("invalidates documents, completeness, signature-evidence, and detail when filing a document", async () => {
    vi.spyOn(atlasApi, "fileEssentialDocument").mockResolvedValue({
      document_id: "doc-99",
      tmf_zone_code: "05.02.02",
      title: "FDA 1572",
      version_index: 1,
    } as never);
    const invalidateSpy = vi.spyOn(atlasQueryClient, "invalidateQueries");

    const mutation = mountComposable(() => useFileEssentialDocumentMutation());
    await mutation.mutateAsync({
      studyKey: STUDY_ID,
      siteKey: SITE_ID,
      tmfZoneCode: "05.02.02",
      title: "FDA 1572",
      fileName: "1572.pdf",
      contentType: "application/pdf",
      contentBase64: "ZGF0YQ==",
      reasonForChange: "Initial filing",
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "documents", STUDY_ID],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "completeness", STUDY_ID],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "signature-evidence"],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "document-detail", "doc-99"],
    });
  });

  it("invalidates blueprint compilations when protocol compilation succeeds", async () => {
    vi.spyOn(blueprintApi, "compileProtocol").mockResolvedValue({
      artifact_id: "art-2",
      protocol_version: "2.0",
    } as never);
    const invalidateSpy = vi.spyOn(blueprintQueryClient, "invalidateQueries");

    const mutation = mountComposable(() => useCompileProtocolMutation());
    await mutation.mutateAsync({
      tenantKey: TENANT_ID,
      studyKey: STUDY_ID,
      protocolVersion: "2.0",
      usdmCanonicalJson: "{}",
      scheduleOfActivities: ["Screening"],
      editCheckRuleIds: [],
      reasonForChange: "Compile v2.0",
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [BLUEPRINT_QUERY_KEY_PREFIX, "compilations", STUDY_ID],
    });
  });
});
