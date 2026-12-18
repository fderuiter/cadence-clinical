import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { parseRuleProps, walkFiles } from "ui/vitest";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, "../..");
const webSrcDir = path.join(appRoot, "src");

function readSfcStyleText(filePath: string): string {
  const content = fs.readFileSync(filePath, "utf-8");
  const dir = path.dirname(filePath);
  return Array.from(
    content.matchAll(/<style\b([^>]*)>([\s\S]*?)<\/style>/gi),
    (m) => {
      const attrs = m[1] || "";
      const inlineCss = m[2] || "";
      const srcMatch = attrs.match(/\bsrc=["']([^"']+)["']/i);
      const externalCss = srcMatch
        ? fs.readFileSync(path.resolve(dir, srcMatch[1]), "utf-8")
        : "";
      return `${externalCss}\n${inlineCss}`;
    }
  ).join("\n");
}

describe("apps/web Design System Harmony — Typography & Tabular Numerals", () => {
  it("scans all Vue, CSS, JS, and TS files in apps/web/src for zero font-variant-numeric: normal overrides and full surface adoption", () => {
    const webVueFiles = walkFiles(webSrcDir, [".vue"]);
    const webSourceFiles = walkFiles(webSrcDir, [".vue", ".css", ".js", ".ts"]);

    const overridingTabularNums = webSourceFiles
      .filter((file) =>
        /font-variant-numeric\s*:\s*normal\b|fontVariantNumeric\s*:\s*["'`]normal["'`]/.test(
          fs.readFileSync(file, "utf-8")
        )
      )
      .map((file) => path.relative(appRoot, file));
    expect(overridingTabularNums).toEqual([]);

    const redundantTableRuleFiles: string[] = [];
    const emptyStyleTagFiles: string[] = [];
    for (const file of webVueFiles) {
      const content = fs.readFileSync(file, "utf-8");
      if (/<style\b(?![^>]*\bsrc\s*=)[^>]*>\s*<\/style>/.test(content)) {
        emptyStyleTagFiles.push(path.relative(appRoot, file));
      }
      for (const styleMatch of content.matchAll(
        /<style\b[^>]*>([\s\S]*?)<\/style>/g
      )) {
        const rules =
          styleMatch[1].match(/[^{}]*\{[^{}]*tabular-nums[^{}]*\}/g) || [];
        for (const rule of rules) {
          const selector = rule.slice(0, rule.indexOf("{")).trim();
          if (
            /(?:^|[\s,])(?:table|th|td|\.[a-z0-9-]*(?:table|matrix))\b/i.test(
              selector
            )
          ) {
            redundantTableRuleFiles.push(
              `${path.relative(appRoot, file)} (${selector.replace(/\s+/g, " ")})`
            );
          }
        }
      }
    }
    expect(redundantTableRuleFiles).toEqual([]);
    expect(emptyStyleTagFiles).toEqual([]);

    const expectedWebAdoptions: ReadonlyArray<[string, string]> = [
      [
        path.join(webSrcDir, "views/ObservationView.vue"),
        ":data-tabular-nums=",
      ],
      [
        path.join(webSrcDir, "components/ecrf/EcrfItemTable.vue"),
        ":data-tabular-nums=",
      ],
      [
        path.join(webSrcDir, "components/ecrf/EcrfSignaturesSection.vue"),
        "tabular-nums",
      ],
      [
        path.join(webSrcDir, "components/clinical/LabGovernanceConsole.vue"),
        "var(--font-variant-numeric-tabular)",
      ],
      [
        path.join(webSrcDir, "components/clinical/SensorTelemetryConsole.vue"),
        "var(--font-variant-numeric-tabular)",
      ],
      [
        path.join(webSrcDir, "views/OverviewView.vue"),
        "var(--font-variant-numeric-tabular)",
      ],
      [
        path.join(webSrcDir, "views/TicketsView.vue"),
        "var(--font-variant-numeric-tabular)",
      ],
    ];
    for (const [filePath, needle] of expectedWebAdoptions) {
      expect(
        fs.readFileSync(filePath, "utf-8"),
        `${path.relative(appRoot, filePath)} must contain ${needle}`
      ).toContain(needle);
    }
  });

  it("aligns apps/web/src/style.css body typography and Inter stylistic sets (ADR-2824)", () => {
    const webStyleCss = fs.readFileSync(
      path.join(webSrcDir, "style.css"),
      "utf-8"
    );
    const webBody = parseRuleProps(webStyleCss, /(?:^|\n)body\s*\{/);
    expect(webBody).not.toBeNull();
    expect(webBody!["font-family"]).toBe("var(--semantic-font-family)");
    expect(webBody!["font-feature-settings"]).toContain('"cv05" 1');
    expect(webBody!["font-feature-settings"]).toContain('"cv08" 1');
  });

  it("enforces zero sub-12px font-size rules and zero custom font-family stacks across all non-test Vue and CSS files in apps/web/src", () => {
    const ignoreTestDirs = new Set([
      "tests",
      "__tests__",
      "node_modules",
      "dist",
      "playwright-report",
      "test-results",
    ]);
    const webVueFiles = walkFiles(webSrcDir, [".vue"], ignoreTestDirs).filter(
      (f) => !f.includes(".test.") && !f.includes(".spec.")
    );
    const webCssFiles = walkFiles(webSrcDir, [".css"], ignoreTestDirs);

    const nonTableVueFiles = webVueFiles.filter(
      (file) => !/<table[\s>]/.test(fs.readFileSync(file, "utf-8"))
    );
    expect(webVueFiles.length).toBeGreaterThanOrEqual(160);
    expect(nonTableVueFiles.length).toBeGreaterThanOrEqual(110);

    const allowedFontFamilies = new Set([
      "inherit",
      "var(--semantic-font-mono)",
      "var(--semantic-font-family)",
      "var(--font-sans)",
      "var(--font)",
      "var(--font-mono)",
    ]);

    const sub12pxViolations: string[] = [];
    const customFontStackViolations: string[] = [];

    for (const file of [...webVueFiles, ...webCssFiles]) {
      const rel = path.relative(appRoot, file);
      const raw = fs.readFileSync(file, "utf-8");
      const clean = raw
        .replace(/\/\*[\s\S]*?\*\//g, "")
        .replace(/url\(\s*(?:"[^"]*"|'[^']*'|[^)]*)\s*\)/gi, "");

      for (const m of clean.matchAll(
        /(?:font-size|--(?:semantic-)?font-size-[a-zA-Z0-9_-]+)\s*:\s*([^;}"'`]+)/gi
      )) {
        const val = m[1].replace(/\s*!important\s*$/i, "").trim();
        for (const numMatch of val.matchAll(
          /([0-9]*\.?[0-9]+)\s*(px|rem|em|%)/gi
        )) {
          const n = parseFloat(numMatch[1]);
          const unit = numMatch[2].toLowerCase();
          if (
            (unit === "px" && n > 0 && n < 12) ||
            (unit === "rem" && n > 0 && n < 0.75) ||
            (unit === "em" && n > 0 && n < 0.75) ||
            (unit === "%" && n > 0 && n < 75)
          ) {
            sub12pxViolations.push(`${rel}: ${val}`);
          }
        }
      }

      const styleSources = file.endsWith(".css")
        ? [clean]
        : Array.from(
            clean.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi),
            (m) => m[1]
          );
      for (const cssBlock of styleSources) {
        for (const m of cssBlock.matchAll(/font-family\s*:\s*([^;}]+)/gi)) {
          const normalized = m[1]
            .replace(/\s*!important\s*$/i, "")
            .replace(/\s+/g, " ")
            .trim();
          if (!allowedFontFamilies.has(normalized)) {
            customFontStackViolations.push(`${rel}: ${normalized}`);
          }
        }
      }
      if (file.endsWith(".vue")) {
        const tpl = clean
          .replace(/<style\b[^>]*>[\s\S]*?<\/style>/gi, "")
          .replace(/<script\b[^>]*>[\s\S]*?<\/script>/gi, "");
        for (const attr of tpl.matchAll(
          /:?style\s*=\s*(?:"([^"]*)"|'([^']*)')/gi
        )) {
          const inlineVal = attr[1] ?? attr[2] ?? "";
          for (const m of inlineVal.matchAll(/font-family\s*:\s*([^;]+)/gi)) {
            const normalized = m[1]
              .replace(/\s*!important\s*$/i, "")
              .replace(/\s+/g, " ")
              .trim();
            if (!allowedFontFamilies.has(normalized)) {
              customFontStackViolations.push(`${rel}: ${normalized}`);
            }
          }
        }
      }
    }

    expect(sub12pxViolations).toEqual([]);
    expect(customFontStackViolations).toEqual([]);
  });

  it("applies --semantic-font-mono and tabular-nums across non-table clinician web views", () => {
    const requiredTypographyTargets = [
      {
        file: path.join(webSrcDir, "components/canvas/StudyCanvasTopbar.vue"),
        monoSelectors: ["#zoom-study", "#zoom-participant"],
        tabularSelectors: [],
      },
      {
        file: path.join(webSrcDir, "components/canvas/StudyDirectoryPanel.vue"),
        monoSelectors: [".study-card-code"],
        tabularSelectors: [".directory-status", ".study-card-sponsor"],
      },
      {
        file: path.join(webSrcDir, "components/canvas/ParticipantsSection.vue"),
        monoSelectors: [".row-select", ".participant-site-code"],
        tabularSelectors: [".status-line"],
      },
      {
        file: path.join(webSrcDir, "components/canvas/CanvasInspector.vue"),
        monoSelectors: [
          ".inspector-title--code",
          ".inspector-mono",
          ".inspector-ref",
        ],
        tabularSelectors: [
          "#inspector-version-forms",
          "#inspector-version-notes",
        ],
      },
      {
        file: path.join(webSrcDir, "views/ObservationView.vue"),
        monoSelectors: [
          '[data-testid="observation-concept"]',
          '[data-testid="observation-value"]',
          ".observation-timestamp",
          "#observation-new-value",
        ],
        tabularSelectors: [
          '[data-testid="observation-value"]',
          "#observation-new-value",
        ],
      },
      {
        file: path.join(webSrcDir, "components/ecrf/EcrfFormPanel.vue"),
        monoSelectors: [
          '[data-testid="ecrf-form-id"]',
          "#ecrf-form-id",
          ".ecrf-item-id-label",
        ],
        tabularSelectors: [
          '[data-testid="ecrf-form-version"]',
          ".ecrf-item-value-control",
          ".ecrf-form-summary",
        ],
      },
      {
        file: path.join(webSrcDir, "components/ecrf/EcrfItemTable.vue"),
        monoSelectors: [
          ".ecrf-item-id-label",
          ".ecrf-item-concept",
          ".ecrf-item-value-control",
          ".ecrf-item-revision",
        ],
        tabularSelectors: [
          ".ecrf-item-value-control",
          ".ecrf-item-revision",
          ".ecrf-sdv-badge",
        ],
      },
      {
        file: path.join(webSrcDir, "views/CtmsView.vue"),
        monoSelectors: ["#ctms-study-input", ".ctms-scope-code"],
        tabularSelectors: [
          ".stat-value",
          "#kpi-total-subjects",
          "#kpi-enrollment-rate",
          "#kpi-sdv-percentage",
          "#kpi-open-queries",
        ],
      },
      {
        file: path.join(webSrcDir, "views/demo/CtmsDemoWorkspace.vue"),
        monoSelectors: ["#ctms-study-input", ".ctms-scope-code"],
        tabularSelectors: [
          ".stat-value",
          "#kpi-total-subjects",
          "#kpi-enrollment-rate",
          "#kpi-sdv-percentage",
          "#kpi-open-queries",
        ],
      },
      {
        file: path.join(webSrcDir, "components/canvas/KernelLineagePanel.vue"),
        monoSelectors: [".amendment-change code"],
        tabularSelectors: [".lineage-total", ".numeric"],
      },
      {
        file: path.join(webSrcDir, "views/TicketsView.vue"),
        monoSelectors: [".scope-filter-input", ".ref-tag"],
        tabularSelectors: [".stat-value", ".column-count", ".sla-mini-badge"],
      },
      {
        file: path.join(webSrcDir, "components/tickets/TicketDetailDrawer.vue"),
        monoSelectors: [".ref-badge", ".entity-id-value", ".sha-hash"],
        tabularSelectors: [".sla-banner", ".comment-time", ".audit-time"],
      },
      {
        file: path.join(webSrcDir, "views/KnowledgeView.vue"),
        monoSelectors: [
          ".knowledge-scope-input",
          ".crumb-slug",
          ".badge-version",
        ],
        tabularSelectors: [".stat-value", ".category-count", ".badge-version"],
      },
    ];

    for (const target of requiredTypographyTargets) {
      const rel = path.relative(appRoot, target.file);
      const styleText = readSfcStyleText(target.file);
      const rules = styleText.match(/[^{}]+\{[^{}]*\}/g) || [];

      for (const sel of target.monoSelectors) {
        const matched = rules.some(
          (r) =>
            r.slice(0, r.indexOf("{")).includes(sel) &&
            r.includes("var(--semantic-font-mono)")
        );
        expect(
          matched,
          `Expected ${rel} selector "${sel}" to set font-family: var(--semantic-font-mono)`
        ).toBe(true);
      }

      for (const sel of target.tabularSelectors) {
        const matched = rules.some(
          (r) =>
            r.slice(0, r.indexOf("{")).includes(sel) &&
            (r.includes("tabular-nums") ||
              r.includes("--font-variant-numeric-tabular"))
        );
        expect(
          matched,
          `Expected ${rel} selector "${sel}" to set tabular-nums`
        ).toBe(true);
      }
    }
  });
});
