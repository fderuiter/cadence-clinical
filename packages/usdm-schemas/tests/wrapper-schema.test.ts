import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  USDMStudySchema,
  USDMV3StudySchema,
  WrapperSchema,
  validateUsdmGraph,
} from "../src/index";

const cdiscUsdm4Full = JSON.parse(
  readFileSync(
    resolve(__dirname, "../../../tests/fixtures/usdm/cdisc_usdm4_full_1.json"),
    "utf8"
  )
);

const sampleUsdmV3 = JSON.parse(
  readFileSync(
    resolve(__dirname, "../../../tests/fixtures/sample_usdm_v3.json"),
    "utf8"
  )
);

describe("USDM v4 WrapperSchema and USDMStudySchema (v3 + v4)", () => {
  it("validates official CDISC USDM v4 Wrapper payloads that UsdmDesignReader.Select imports", () => {
    const wrapperResult = WrapperSchema.safeParse(cdiscUsdm4Full);
    expect(wrapperResult.success).toBe(true);

    const studyResult = USDMStudySchema.safeParse(cdiscUsdm4Full);
    expect(studyResult.success).toBe(true);

    const graphResult = validateUsdmGraph(cdiscUsdm4Full);
    expect(graphResult.valid).toBe(true);
  });

  it("preserves USDM v3 root-study support in USDMV3StudySchema and USDMStudySchema", () => {
    const v3Direct = USDMV3StudySchema.safeParse(sampleUsdmV3);
    expect(v3Direct.success).toBe(true);

    const v3ViaUnion = USDMStudySchema.safeParse(sampleUsdmV3);
    expect(v3ViaUnion.success).toBe(true);

    // A v3 root-study object is not a v4 Wrapper.
    expect(WrapperSchema.safeParse(sampleUsdmV3).success).toBe(false);
  });

  it("rejects version/wrapper mismatches and incomplete USDM v4 wrappers", () => {
    const invalidCases = [
      { usdmVersion: "3.0.0", study: {} },
      { study: {} },
      { usdmVersion: "4.0.0" },
      { id: "STUDY-4", name: "Root study claiming v4", usdmVersion: "4.0.0" },
      {
        usdmVersion: "4.0.0",
        study: { id: "S1", name: "Empty versions", versions: [] },
      },
      {
        usdmVersion: "4.0.0",
        study: {
          id: "S1",
          name: "Empty designs",
          versions: [{ id: "SV1", studyDesigns: [] }],
        },
      },
    ];

    for (const candidate of invalidCases) {
      expect(WrapperSchema.safeParse(candidate).success).toBe(false);
      expect(USDMStudySchema.safeParse(candidate).success).toBe(false);
    }
  });

  it("preserves .parse, cloned defaults, integer checks, and v4 passthrough keys without zod", () => {
    const firstV3 = USDMV3StudySchema.parse({ id: "STUDY-MIN-1" });
    const secondV3 = USDMV3StudySchema.parse({ id: "STUDY-MIN-2" });
    expect(firstV3.usdmVersion).toBe("3.0");
    expect(firstV3.name).toBe("");
    expect(firstV3.protocolTitle).toBe("");
    expect(firstV3.studyDesigns).toEqual([]);
    firstV3.studyDesigns.push({
      id: "SD-1",
      name: "Design 1",
      arms: [],
      epochs: [],
      encounters: [],
      activities: [],
      biomedicalConcepts: [],
      eligibilityCriteria: [],
    });
    expect(secondV3.studyDesigns).toEqual([]);

    expect(() =>
      USDMV3StudySchema.parse({
        id: "STUDY-BAD-INT",
        studyDesigns: [
          {
            id: "SD-1",
            name: "Design 1",
            epochs: [{ id: "EP-1", name: "Screening", sequenceNumber: 1.5 }],
          },
        ],
      })
    ).toThrow(/integer/i);

    const parsedV4 = WrapperSchema.parse({
      usdmVersion: "4.0.0",
      customWrapperMeta: "keep-wrapper-key",
      study: {
        id: "STUDY-V4-PASS",
        extensionAttributes: [{ id: "EXT-1", value: "preserved" }],
        versions: [
          {
            id: "SV-1",
            customVersionTag: "v4-draft",
            studyDesigns: [
              {
                id: "SD-1",
                customDesignField: 42,
              },
            ],
          },
        ],
      },
    });
    expect(parsedV4.customWrapperMeta).toBe("keep-wrapper-key");
    expect(parsedV4.study.extensionAttributes).toEqual([
      { id: "EXT-1", value: "preserved" },
    ]);
    expect(parsedV4.study.versions[0].customVersionTag).toBe("v4-draft");
    expect(parsedV4.study.versions[0].studyDesigns[0].customDesignField).toBe(
      42
    );
  });
});
