import { describe, expect, it } from "vitest";
import {
  collectLineCounts,
  compareLineCounts,
  compareToBase,
  countFileLines,
  sourceGlobs,
} from "./ratchet.mjs";

describe("frontend line-count high-water-mark ratchet", () => {
  it("scans packages/ui/src/components/ alongside app sources", () => {
    expect(
      sourceGlobs.some((glob) =>
        glob.startsWith("packages/ui/src/components/**")
      )
    ).toBe(true);
  });

  it("counts exact file lines matching ESLint max-lines semantics", () => {
    expect(countFileLines("")).toBe(0);
    expect(countFileLines("a\nb\nc\n")).toBe(3);
    expect(countFileLines("a\nb\nc")).toBe(3);
    expect(countFileLines(`${"line\n".repeat(300)}`)).toBe(300);
    expect(countFileLines(`${"line\n".repeat(301)}`)).toBe(301);
  });

  it("fails when a baselined file grows by +1 line", () => {
    const baseline = {
      "apps/web/src/views/LegacyView.vue": 500,
    };
    const observed = {
      "apps/web/src/views/LegacyView.vue": 501,
    };
    const failures = [];
    compareLineCounts(observed, baseline, failures);
    expect(failures).toHaveLength(1);
    expect(failures[0]).toContain("apps/web/src/views/LegacyView.vue");
    expect(failures[0]).toContain("501 lines, allowed 500");
  });

  it("passes when a baselined file shrinks or stays at its cap", () => {
    const baseline = {
      "apps/web/src/views/LegacyView.vue": 500,
      "packages/ui/src/components/ClinicalDataTable.vue": 1755,
    };
    const observed = {
      "apps/web/src/views/LegacyView.vue": 420,
      "packages/ui/src/components/ClinicalDataTable.vue": 1755,
    };
    const failures = [];
    compareLineCounts(observed, baseline, failures);
    expect(failures).toEqual([]);
  });

  it("fails when a new 301-line file is added under packages/ui/src/components/", () => {
    const newUiComponent = "packages/ui/src/components/NewLargeWidget.vue";
    const observedLineCounts = collectLineCounts(
      [
        {
          filePath: newUiComponent,
          source: `${"// line\n".repeat(301)}`,
          messages: [{ ruleId: "max-lines", line: 301, column: 1 }],
        },
      ],
      (p) => p
    );
    expect(observedLineCounts).toEqual({ [newUiComponent]: 301 });

    const failures = [];
    compareLineCounts(observedLineCounts, {}, failures);
    expect(failures).toHaveLength(1);
    expect(failures[0]).toContain(newUiComponent);
    expect(failures[0]).toContain("301 lines");
  });

  it("rejects raising a lineCounts cap or adding a new entry in compareToBase", () => {
    const previousBaseline = {
      eslint: {},
      dependencies: {},
      lineCounts: {
        "apps/web/src/views/LegacyView.vue": 500,
      },
    };
    const raisedBaseline = {
      eslint: {},
      dependencies: {},
      lineCounts: {
        "apps/web/src/views/LegacyView.vue": 501,
        "packages/ui/src/components/NewLargeWidget.vue": 310,
      },
    };
    const failures = [];
    compareToBase(raisedBaseline, failures, { previousBaseline });
    expect(failures).toHaveLength(2);
    expect(failures[0]).toContain("lineCounts baseline");
    expect(failures[0]).toContain("LegacyView.vue");
    expect(failures[1]).toContain("NewLargeWidget.vue");
  });

  it("allows lowering a lineCounts cap or deleting a shrunk file in compareToBase", () => {
    const previousBaseline = {
      eslint: {},
      dependencies: {},
      lineCounts: {
        "apps/web/src/views/LegacyView.vue": 500,
        "apps/web/src/views/ShrunkView.vue": 400,
      },
    };
    const shrunkBaseline = {
      eslint: {},
      dependencies: {},
      lineCounts: {
        "apps/web/src/views/LegacyView.vue": 450,
      },
    };
    const failures = [];
    compareToBase(shrunkBaseline, failures, { previousBaseline });
    expect(failures).toEqual([]);
  });
});
