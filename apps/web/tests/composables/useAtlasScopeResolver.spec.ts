import { afterEach, describe, expect, it, vi } from "vitest";
import { kernelStudiesApi } from "../../src/api/kernel/studies";
import { clearAtlasQueryCache } from "../../src/composables/useAtlasQueries";
import {
  extractUuidFromKernelRef,
  formatClinicalScopeLabel,
  useAtlasScopeResolver,
} from "../../src/composables/atlas/useAtlasScopeResolver";

const STUDY_UUID = "22222222-2222-4222-8222-222222222222";
const SITE_UUID = "33333333-3333-4333-8333-333333333333";

describe("useAtlasScopeResolver", () => {
  afterEach(() => {
    clearAtlasQueryCache();
    vi.restoreAllMocks();
  });

  it("extracts canonical lowercase UUIDs from Kernel NodeRef strings", () => {
    expect(
      extractUuidFromKernelRef(`Study:${STUDY_UUID.toUpperCase()}@4`)
    ).toBe(STUDY_UUID);
    expect(extractUuidFromKernelRef(`Site:${SITE_UUID}`)).toBe(SITE_UUID);
    expect(extractUuidFromKernelRef(STUDY_UUID)).toBe(STUDY_UUID);
    expect(extractUuidFromKernelRef("not-a-uuid")).toBeNull();
    expect(extractUuidFromKernelRef("")).toBeNull();
  });

  it("never exposes raw UUIDs via formatClinicalScopeLabel", () => {
    expect(formatClinicalScopeLabel(SITE_UUID, "SITE-101")).toBe("SITE-101");
    expect(formatClinicalScopeLabel(SITE_UUID, null, "Selected site")).toBe(
      "Selected site"
    );
    expect(formatClinicalScopeLabel("SITE-101", null, "Selected site")).toBe(
      "SITE-101"
    );
  });

  it("resolves human-readable study and site codes via TanStack Query and caches catalog lookups", async () => {
    const listStudiesSpy = vi
      .spyOn(kernelStudiesApi, "listStudies")
      .mockResolvedValue([
        {
          ref: `Study:${STUDY_UUID}@1`,
          code: "CAD-101",
          title: "Phase III Cardiology",
        },
      ] as never);
    const listSitesSpy = vi
      .spyOn(kernelStudiesApi, "listSites")
      .mockResolvedValue([
        {
          ref: `Site:${SITE_UUID}@2`,
          code: "SITE-101",
          name: "Boston General",
        },
      ] as never);

    const resolver = useAtlasScopeResolver();
    const resolved = await resolver.resolveStudyAndSiteScope({
      study: "cad-101",
      site: "site-101",
      requireSite: true,
    });

    expect(resolved).toEqual({
      studyKey: STUDY_UUID,
      siteKey: SITE_UUID,
      studyDisplayCode: "CAD-101",
      siteDisplayCode: "SITE-101",
      guidance: "",
    });
    expect(resolver.resolveStudyDisplayCode(STUDY_UUID)).toBe("CAD-101");
    expect(resolver.resolveSiteDisplayCode(SITE_UUID)).toBe("SITE-101");

    // Second lookup hits TanStack Query cache without re-querying Kernel.
    const second = await resolver.resolveStudyScope("CAD-101");
    expect(second?.key).toBe(STUDY_UUID);
    expect(listStudiesSpy).toHaveBeenCalledTimes(1);
    expect(listSitesSpy).toHaveBeenCalledTimes(1);
  });

  it("returns actionable guidance when a study or site code cannot be resolved", async () => {
    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      { ref: `Study:${STUDY_UUID}@1`, code: "CAD-101", title: "CAD-101" },
    ] as never);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([] as never);

    const resolver = useAtlasScopeResolver();
    const unknownStudy = await resolver.resolveStudyAndSiteScope({
      study: "UNKNOWN-999",
      site: "SITE-101",
    });
    expect(unknownStudy.studyKey).toBeNull();
    expect(unknownStudy.guidance).toContain("UNKNOWN-999");

    const unknownSite = await resolver.resolveStudyAndSiteScope({
      study: "CAD-101",
      site: "UNKNOWN-SITE",
      requireSite: true,
    });
    expect(unknownSite.siteKey).toBeNull();
    expect(unknownSite.guidance).toContain("UNKNOWN-SITE");
  });
});
