import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import * as rootUi from "../index.js";
import {
  collectDefinedCssVars,
  contrastRatio,
  extractVarUsagesWithoutFallback,
  findHardcodedColorLiterals,
  loadUiDesignTokens,
  parseCssBlockVars,
  parseRuleProps,
  resolveCssColorExpr,
  resolveVar,
  walkFiles,
} from "../src/testing/harmonyHelpers.js";
import { walkCssRuleBlocks } from "../../../scripts/eslint/shared.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../..");
const uiDir = path.join(repoRoot, "packages/ui");
const docsComponentsDir = path.join(repoRoot, "docs/components");

const EXPECTED_KEYBOARD_HELPERS = [
  "use2DGrid",
  "useFocusTrap",
  "hasActiveModalFocusTrap",
  "getTopActiveModalContainer",
  "getFocusableElements",
  "useEscapeClose",
];

const EXPECTED_FLOATING_HELPERS = [
  "computeFloatingPosition",
  "getVisualViewportBounds",
  "observeVisualViewport",
  "useFloatingPosition",
  "useViewportMaxHeight",
];

const EXPECTED_THEME_FUNCTIONS = [
  "applyThemeToDocument",
  "bootstrapTheme",
  "cycleThemePreference",
  "detectSystemDarkPreference",
  "normalizeThemePreference",
  "readStoredThemePreference",
  "resolveEffectiveTheme",
  "subscribeThemeSync",
  "useTheme",
  "writeStoredThemePreference",
];

const EXPECTED_THEME_CONSTANTS = [
  "PREFERS_DARK_MEDIA_QUERY",
  "THEME_CHANGE_EVENT",
  "THEME_MODES",
  "THEME_STORAGE_KEY",
];

function extractScripts(filePath, raw) {
  if (!filePath.endsWith(".vue")) return [raw];
  const blocks = [];
  const scriptRe = /<script\b[^>]*>([\s\S]*?)<\/script>/gi;
  let match;
  while ((match = scriptRe.exec(raw)) !== null) {
    blocks.push(match[1]);
  }
  return blocks;
}

function collectDeclaredFunctionsAndVars(ast) {
  const localBindings = new Set();
  function visit(node) {
    if (!node || typeof node !== "object") return;
    if (
      (node.type === "FunctionDeclaration" ||
        node.type === "FunctionExpression") &&
      node.id?.name
    ) {
      localBindings.add(node.id.name);
    } else if (
      node.type === "VariableDeclarator" &&
      node.id?.type === "Identifier"
    ) {
      localBindings.add(node.id.name);
    } else if (
      (node.type === "ImportSpecifier" ||
        node.type === "ImportDefaultSpecifier") &&
      node.local?.name
    ) {
      localBindings.add(node.local.name);
    }
    for (const key of Object.keys(node)) {
      if (key === "loc" || key === "comments") continue;
      const child = node[key];
      if (Array.isArray(child)) child.forEach(visit);
      else if (child && typeof child === "object") visit(child);
    }
  }
  visit(ast);
  return localBindings;
}

describe("Design System Harmony & packages/ui Leaf Contracts", () => {
  const {
    tokensCss,
    responsiveCss,
    lightTheme,
    darkOverrides,
    darkTheme,
    autoDarkTheme,
    uiDefinedVars,
  } = loadUiDesignTokens();

  describe("Requirement 1: Complete packages/ui Surface & TypeScript Declarations", () => {
    const discoveredSfcFiles = walkFiles(path.join(uiDir, "src/components"), [
      ".vue",
    ]).sort();
    const discoveredVueNames = discoveredSfcFiles
      .map((f) => path.basename(f, ".vue"))
      .sort();

    it("exposes every discovered shared Vue SFC from root index.js with zero unexported SFCs", () => {
      expect(discoveredVueNames.length).toBeGreaterThanOrEqual(31);
      for (const name of discoveredVueNames) {
        expect(rootUi[name], `root index.js missing ${name}`).toBeDefined();
      }
    });

    it("exposes all 6 keyboard interaction helpers, floating position helpers, theme controller helpers, and createSrOnlyActionButton from root index.js", () => {
      expect(EXPECTED_KEYBOARD_HELPERS).toHaveLength(6);
      expect(EXPECTED_FLOATING_HELPERS).toHaveLength(5);
      expect(EXPECTED_THEME_FUNCTIONS).toHaveLength(10);
      expect(EXPECTED_THEME_CONSTANTS).toHaveLength(4);
      for (const helperName of [
        ...EXPECTED_KEYBOARD_HELPERS,
        ...EXPECTED_FLOATING_HELPERS,
        ...EXPECTED_THEME_FUNCTIONS,
        "createSrOnlyActionButton",
      ]) {
        expect(
          rootUi[helperName],
          `root index.js missing ${helperName}`
        ).toBeTypeOf("function");
      }
      for (const constName of EXPECTED_THEME_CONSTANTS) {
        expect(
          rootUi[constName],
          `root index.js missing ${constName}`
        ).toBeDefined();
      }
    });

    it("declares complete TypeScript definitions for all discovered components (colocated .d.ts + barrel) and helpers in index.d.ts", () => {
      const rootDts = fs.readFileSync(path.join(uiDir, "index.d.ts"), "utf-8");
      const reExportedDts = Array.from(
        rootDts.matchAll(/export \* from "(\.\/[^"]+)\.js";/g),
        (m) => {
          const candidate = path.join(uiDir, `${m[1]}.d.ts`);
          return fs.existsSync(candidate)
            ? fs.readFileSync(candidate, "utf-8")
            : "";
        }
      ).join("\n");
      const dts = `${rootDts}\n${reExportedDts}`;
      const componentsBarrelDts = fs.readFileSync(
        path.join(uiDir, "components.d.ts"),
        "utf-8"
      );

      for (const sfcFile of discoveredSfcFiles) {
        const componentName = path.basename(sfcFile, ".vue");
        const colocatedDtsPath = sfcFile.replace(/\.vue$/, ".d.ts");
        expect(
          fs.existsSync(colocatedDtsPath),
          `Missing colocated declaration file for ${componentName}`
        ).toBe(true);
        const colocatedDts = fs.readFileSync(colocatedDtsPath, "utf-8");
        expect(colocatedDts).toMatch(
          new RegExp(`export (?:declare )?const ${componentName}:`)
        );
        const relBarrelImport =
          "./" +
          path
            .relative(uiDir, sfcFile)
            .split(path.sep)
            .join("/")
            .replace(/\.vue$/, ".js");
        expect(componentsBarrelDts).toContain(
          `export * from "${relBarrelImport}";`
        );
      }

      for (const helperName of [
        ...EXPECTED_KEYBOARD_HELPERS,
        ...EXPECTED_FLOATING_HELPERS,
        ...EXPECTED_THEME_FUNCTIONS,
        ...EXPECTED_THEME_CONSTANTS,
        "createSrOnlyActionButton",
      ]) {
        expect(dts).toMatch(
          new RegExp(`export (?:declare )?(?:function|const) ${helperName}\\b`)
        );
      }
    });
  });

  describe("Requirement 2: Documentation Package Naming", () => {
    it('uses active package name "ui" with zero stale "@cadence/ui" imports across component docs and README', () => {
      const docFiles = [
        path.join(uiDir, "README.md"),
        ...walkFiles(docsComponentsDir, [".md"]),
      ];
      expect(docFiles.length).toBeGreaterThanOrEqual(4);

      for (const docPath of docFiles) {
        const content = fs.readFileSync(docPath, "utf-8");
        expect(
          content,
          `Found stale @cadence/ui in ${path.relative(repoRoot, docPath)}`
        ).not.toContain("@cadence/ui");
      }

      const indexDoc = fs.readFileSync(
        path.join(docsComponentsDir, "index.md"),
        "utf-8"
      );
      expect(indexDoc).toContain('@import "ui/tokens.css"');

      const modalDoc = fs.readFileSync(
        path.join(docsComponentsDir, "modal.md"),
        "utf-8"
      );
      expect(modalDoc).toContain('from "ui"');
    });
  });

  describe("Requirement 3 & Guardrails: Standardized Semantic Aliases & ADR-2166 / ADR-2635", () => {
    it("centralizes shared :root semantic aliases, dark-mode mirrors, resets, focus outlines, and utilities in packages/ui", () => {
      const autoDarkMatch = tokensCss.match(
        /@media\s*\(prefers-color-scheme:\s*dark\)\s*\{[\s\S]*?:root\[data-theme="auto"\]\s*\{([\s\S]*?)\}/
      );
      expect(autoDarkMatch).not.toBeNull();
      const autoDarkBody = autoDarkMatch[1];

      const requiredSharedAliases = [
        "--primary",
        "--primary-dark",
        "--primary-light",
        "--accent",
        "--accent-light",
        "--accent-bg",
        "--text-main",
        "--text-muted",
        "--bg-main",
        "--bg-card",
        "--neutral-dark",
        "--neutral-light",
        "--border",
        "--border-control",
        "--success",
        "--success-bg",
        "--warning",
        "--warning-bg",
        "--error",
        "--error-bg",
        "--danger",
        "--danger-bg",
        "--font",
      ];

      for (const alias of requiredSharedAliases) {
        expect(
          lightTheme[alias],
          `tokens.css :root missing ${alias}`
        ).toBeDefined();
        expect(lightTheme[alias]).toMatch(/^var\(--semantic-/);
        if (alias !== "--font") {
          expect(
            darkOverrides[alias],
            `tokens.css dark theme missing ${alias}`
          ).toBe(lightTheme[alias]);
          expect(autoDarkBody).toContain(`${alias}: ${lightTheme[alias]};`);
        }
      }

      expect(parseRuleProps(tokensCss, /\*\s*\{/)).toMatchObject({
        "box-sizing": "border-box",
        margin: "0",
        padding: "0",
      });
      expect(parseRuleProps(tokensCss, /\.form-actions\s*\{/)).toMatchObject({
        display: "flex",
        "justify-content": "flex-end",
      });
      expect(tokensCss).toMatch(
        /:where\(\[role="button"\],\s*\[tabindex\]:not\(\[tabindex="-1"\]\)\):focus-visible\s*\{/
      );
      expect(tokensCss).toMatch(
        /:where\(\s*:is\(\s*button,\s*\[role="button"\],\s*summary,/
      );
      expect(responsiveCss).toMatch(
        /\.touch-target,\s*\.min-touch-target\s*\{/
      );
      expect(responsiveCss).toMatch(/\.touch-target-interactive\s*\{/);
    });

    it("preserves ADR-2166 runtime custom properties and 48px minimum touch targets", () => {
      expect(lightTheme["--touch-target-min"]).toBe("48px");
      expect(lightTheme["--semantic-touch-target-min"]).toBe(
        "var(--touch-target-min)"
      );
    });

    it("reserves --semantic-color-ai* exclusively for AI content across packages/ui", () => {
      const statusBlocks =
        tokensCss.match(
          /\.(status-[a-z-]+|validation-[a-z-]+|sync-badge|has-error|lookup-[a-z-]+)[^{]*\{[^}]*\}/g
        ) || [];
      for (const block of statusBlocks) {
        expect(block).not.toContain("--semantic-color-ai");
      }

      const sourceFiles = walkFiles(path.join(uiDir, "src"), [
        ".vue",
        ".css",
        ".js",
        ".ts",
      ]);
      const unauthorizedAiTokenFiles = [];
      for (const file of sourceFiles) {
        const rel = path.relative(uiDir, file).split(path.sep).join("/");
        const text = fs
          .readFileSync(file, "utf-8")
          .replace(/\/\*[\s\S]*?\*\//g, "");
        if (/--(?:semantic-)?color-ai(?:-[a-zA-Z0-9_-]+)?\b/.test(text)) {
          unauthorizedAiTokenFiles.push(rel);
        }
      }
      expect(unauthorizedAiTokenFiles).toEqual([]);
    });
  });

  describe("Requirement 4: Zero Unresolved CSS Variable References Without Fallbacks", () => {
    it("reports zero unresolved CSS variable references across packages/ui", () => {
      const uiFiles = [
        path.join(uiDir, "index.js"),
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        ...walkFiles(path.join(uiDir, "src"), [".js", ".ts", ".vue", ".css"]),
      ];

      const unresolved = [];
      for (const file of uiFiles) {
        const content = fs.readFileSync(file, "utf-8");
        const localDefs = collectDefinedCssVars(content);
        for (const varName of extractVarUsagesWithoutFallback(content)) {
          if (!uiDefinedVars.has(varName) && !localDefs.has(varName)) {
            unresolved.push(`${path.relative(uiDir, file)} -> ${varName}`);
          }
        }
      }
      expect(unresolved).toEqual([]);
    });
  });

  describe("Requirement 5 & 6: Paired Light/Dark Themes & >= 4.5:1 WCAG 2.1 AA Contrast", () => {
    const semanticContrastPairs = [
      ["--semantic-color-text", "--semantic-color-surface"],
      ["--semantic-color-text", "--semantic-color-surface-muted"],
      ["--semantic-color-text-muted", "--semantic-color-surface"],
      ["--semantic-color-text-muted", "--semantic-color-surface-muted"],
      ["--semantic-color-text-muted", "--semantic-color-surface-header"],
      ["--semantic-color-text-dark", "--semantic-color-surface"],
      ["--semantic-color-text-dark", "--semantic-color-surface-muted"],
      ["--semantic-color-text-body", "--semantic-color-surface"],
      ["--semantic-color-text-body", "--semantic-color-surface-muted"],
      ["--semantic-color-text-secondary", "--semantic-color-surface"],
      ["--semantic-color-text-secondary", "--semantic-color-surface-muted"],
      ["--semantic-color-text-subtle", "--semantic-color-surface"],
      ["--semantic-color-text-subtle", "--semantic-color-surface-muted"],
      ["--semantic-color-primary", "--semantic-color-surface"],
      ["--semantic-color-primary", "--semantic-color-primary-light"],
      ["--semantic-color-text-on-primary", "--semantic-color-primary"],
      ["--semantic-color-primary-dark", "--semantic-color-surface"],
      ["--semantic-color-primary-dark", "--semantic-color-primary-light"],
      ["--semantic-color-accent", "--semantic-color-surface"],
      ["--semantic-color-accent", "--semantic-color-accent-bg"],
      ["--semantic-color-interactive-primary", "--semantic-color-surface"],
      ["--semantic-color-interactive-brand", "--semantic-color-surface"],
      ["--semantic-color-success", "--semantic-color-surface"],
      ["--semantic-color-success", "--semantic-color-success-bg"],
      ["--semantic-color-success-dark", "--semantic-color-surface"],
      ["--semantic-color-success-dark", "--semantic-color-success-bg"],
      ["--semantic-color-warning", "--semantic-color-surface"],
      ["--semantic-color-warning", "--semantic-color-warning-bg"],
      ["--semantic-color-warning-text", "--semantic-color-warning-bg"],
      ["--semantic-color-warning-text", "--semantic-color-warning-bg-light"],
      ["--semantic-color-warning-text", "--semantic-color-warning-bg-badge"],
      ["--semantic-color-warning-text-dark", "--semantic-color-warning-bg"],
      [
        "--semantic-color-warning-text-dark",
        "--semantic-color-warning-bg-light",
      ],
      [
        "--semantic-color-warning-text-dark",
        "--semantic-color-warning-bg-badge",
      ],
      ["--semantic-color-error", "--semantic-color-surface"],
      ["--semantic-color-error", "--semantic-color-error-bg"],
      ["--semantic-color-error-dark", "--semantic-color-surface"],
      ["--semantic-color-error-dark", "--semantic-color-error-bg"],
      ["--semantic-color-info", "--semantic-color-surface"],
      ["--semantic-color-info", "--semantic-color-info-bg"],
      ["--semantic-color-info", "--semantic-color-info-light"],
      ["--semantic-color-ai", "--semantic-color-surface"],
      ["--semantic-color-ai", "--semantic-color-ai-bg"],
      ["--semantic-color-text-on-solid", "--semantic-color-warning-dark"],
      ["--semantic-color-text-on-solid", "--semantic-color-warning-action"],
      [
        "--semantic-color-text-on-solid",
        "--semantic-color-success-interactive",
      ],
      ["--semantic-color-text-on-solid", "--semantic-color-success-accent"],
      ["--semantic-color-text-on-solid", "--semantic-color-wallet-start"],
      ["--semantic-color-text-on-solid", "--semantic-color-wallet-end"],
      ["--semantic-color-teal-text", "--semantic-color-teal-bg"],
      ["--semantic-color-indigo-text", "--semantic-color-indigo-bg"],
      ["--semantic-color-purple-text", "--semantic-color-purple-bg"],
      ["--semantic-badge-draft-text", "--semantic-badge-draft-bg"],
      ["--semantic-badge-verified-text", "--semantic-badge-verified-bg"],
      ["--semantic-badge-queried-text", "--semantic-badge-queried-bg"],
      ["--semantic-badge-frozen-text", "--semantic-badge-frozen-bg"],
      ["--semantic-badge-signed-text", "--semantic-badge-signed-bg"],
      ["--semantic-badge-locked-text", "--semantic-badge-locked-bg"],
      ["--semantic-badge-warning-text", "--semantic-badge-warning-bg"],
      ["--semantic-badge-error-text", "--semantic-badge-error-bg"],
    ];

    it("achieves >= 4.5:1 WCAG AA contrast across all shared semantic pairs in light theme", () => {
      for (const [fgVar, bgVar] of semanticContrastPairs) {
        const fgHex = resolveVar(fgVar, lightTheme);
        const bgHex = resolveVar(bgVar, lightTheme);
        expect(fgHex, `Missing light ${fgVar}`).toMatch(/^#[0-9a-fA-F]{3,6}$/);
        expect(bgHex, `Missing light ${bgVar}`).toMatch(/^#[0-9a-fA-F]{3,6}$/);
        const ratio = contrastRatio(fgHex, bgHex);
        expect(
          ratio,
          `Light contrast ${fgVar} (${fgHex}) on ${bgVar} (${bgHex}) = ${ratio.toFixed(2)}:1`
        ).toBeGreaterThanOrEqual(4.5);
      }
    });

    it("defines paired dark-theme semantic tokens and achieves >= 4.5:1 WCAG AA contrast in dark theme", () => {
      expect(Object.keys(darkOverrides).length).toBeGreaterThan(30);
      expect(tokensCss).toContain("@media (prefers-color-scheme: dark)");
      expect(tokensCss).toContain(':root[data-theme="auto"]');

      for (const [fgVar, bgVar] of semanticContrastPairs) {
        const fgHex = resolveVar(fgVar, darkTheme);
        const bgHex = resolveVar(bgVar, darkTheme);
        expect(fgHex, `Missing dark ${fgVar}`).toMatch(/^#[0-9a-fA-F]{3,6}$/);
        expect(bgHex, `Missing dark ${bgVar}`).toMatch(/^#[0-9a-fA-F]{3,6}$/);
        const ratio = contrastRatio(fgHex, bgHex);
        expect(
          ratio,
          `Dark contrast ${fgVar} (${fgHex}) on ${bgVar} (${bgHex}) = ${ratio.toFixed(2)}:1`
        ).toBeGreaterThanOrEqual(4.5);
      }
    });

    it("achieves >= 4.5:1 label contrast and >= 3:1 active indicator contrast across all ClinicalTabs variants in light and dark themes", () => {
      const clinicalTabsSfc = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalTabs.vue"),
        "utf-8"
      );
      const styleMatch = clinicalTabsSfc.match(
        /<style\s+scoped>([\s\S]*?)<\/style>/
      );
      expect(styleMatch).not.toBeNull();
      const tabsCss = styleMatch[1];

      const triggerBase = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-trigger\s*\{/
      );
      expect(triggerBase).not.toBeNull();
      expect(triggerBase.appearance).toBe("none");
      expect(triggerBase["border-style"]).toBe("solid");
      expect(triggerBase["min-height"]).toBe("44px");
      expect(triggerBase["min-width"]).toBe("44px");

      const badgeBase = parseRuleProps(tabsCss, /\.clinical-tabs-badge\s*\{/);
      expect(badgeBase).not.toBeNull();
      expect(badgeBase["font-variant-numeric"]).toBe("tabular-nums");

      const underlineTrigger = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-underline\s+\.clinical-tabs-trigger\s*\{/
      );
      const underlineActive = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-underline\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s*\{/
      );
      const underlineActiveBadge = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-underline\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s+\.clinical-tabs-badge\s*\{/
      );

      const pillsTrigger = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-pills\s+\.clinical-tabs-trigger\s*\{/
      );
      const pillsActive = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-pills\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s*\{/
      );
      const solidActiveBadge = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-pills\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s+\.clinical-tabs-badge,\s*\.clinical-tabs-list\.variant-segmented\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s+\.clinical-tabs-badge\s*\{/
      );

      const segmentedList = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-segmented\s*\{/
      );
      const segmentedTrigger = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-segmented\s+\.clinical-tabs-trigger\s*\{/
      );
      const segmentedActive = parseRuleProps(
        tabsCss,
        /\.clinical-tabs-list\.variant-segmented\s+\.clinical-tabs-trigger\[aria-selected="true"\]\s*\{/
      );

      for (const [mode, map] of [
        ["light", lightTheme],
        ["dark", darkTheme],
      ]) {
        const surfaceBg = resolveVar("--semantic-color-surface", map);
        const headerBg = resolveVar("--semantic-color-surface-header", map);

        const underlineInactiveFg = resolveCssColorExpr(
          underlineTrigger.color,
          map
        );
        const underlineActiveFg = resolveCssColorExpr(
          underlineActive.color,
          map
        );
        const underlineIndicator = resolveCssColorExpr(
          underlineActive["border-bottom-color"],
          map
        );
        for (const hostBg of [surfaceBg, headerBg]) {
          expect(
            contrastRatio(underlineInactiveFg, hostBg),
            `underline inactive label (${mode})`
          ).toBeGreaterThanOrEqual(4.5);
          expect(
            contrastRatio(underlineActiveFg, hostBg),
            `underline active label (${mode})`
          ).toBeGreaterThanOrEqual(4.5);
          expect(
            contrastRatio(underlineIndicator, hostBg),
            `underline active indicator (${mode})`
          ).toBeGreaterThanOrEqual(3.0);
        }
        expect(
          contrastRatio(
            resolveCssColorExpr(underlineActiveBadge.color, map),
            resolveCssColorExpr(underlineActiveBadge["background-color"], map)
          ),
          `underline active badge (${mode})`
        ).toBeGreaterThanOrEqual(4.5);

        const pillsInactiveBg = resolveCssColorExpr(
          pillsTrigger["background-color"],
          map
        );
        const pillsInactiveFg = resolveCssColorExpr(pillsTrigger.color, map);
        const pillsActiveBg = resolveCssColorExpr(
          pillsActive["background-color"],
          map
        );
        const pillsActiveFg = resolveCssColorExpr(pillsActive.color, map);
        expect(
          contrastRatio(pillsInactiveFg, pillsInactiveBg),
          `pills inactive label (${mode})`
        ).toBeGreaterThanOrEqual(4.5);
        expect(
          contrastRatio(pillsActiveFg, pillsActiveBg),
          `pills active label (${mode})`
        ).toBeGreaterThanOrEqual(4.5);
        expect(
          contrastRatio(pillsActiveBg, pillsInactiveBg),
          `pills active vs inactive (${mode})`
        ).toBeGreaterThanOrEqual(3.0);
        for (const hostBg of [surfaceBg, headerBg]) {
          expect(
            contrastRatio(pillsActiveBg, hostBg),
            `pills active indicator vs surface (${mode})`
          ).toBeGreaterThanOrEqual(3.0);
        }
        expect(
          contrastRatio(
            resolveCssColorExpr(solidActiveBadge.color, map),
            resolveCssColorExpr(solidActiveBadge["background-color"], map)
          ),
          `pills/segmented active badge (${mode})`
        ).toBeGreaterThanOrEqual(4.5);

        const trackBg = resolveCssColorExpr(
          segmentedList["background-color"],
          map
        );
        const segInactiveFg = resolveCssColorExpr(segmentedTrigger.color, map);
        const segActiveBg = resolveCssColorExpr(
          segmentedActive["background-color"],
          map
        );
        const segActiveFg = resolveCssColorExpr(segmentedActive.color, map);
        expect(
          contrastRatio(segInactiveFg, trackBg),
          `segmented inactive label (${mode})`
        ).toBeGreaterThanOrEqual(4.5);
        expect(
          contrastRatio(segActiveFg, segActiveBg),
          `segmented active label (${mode})`
        ).toBeGreaterThanOrEqual(4.5);
        expect(
          contrastRatio(segActiveBg, trackBg),
          `segmented active indicator vs track (${mode})`
        ).toBeGreaterThanOrEqual(3.0);
      }
    });

    it("achieves >= 4.5:1 WCAG AA contrast on centralized .btn-primary and matrix rules in tokens.css", () => {
      const btnPrimary = parseRuleProps(
        tokensCss,
        /\.btn-primary,\s*\.btn\.btn-primary\s*\{/
      );
      expect(btnPrimary).not.toBeNull();
      const btnPrimaryHover = parseRuleProps(
        tokensCss,
        /\.can-hover\s+\.btn-primary:not\(:disabled\):not\(\[aria-disabled="true"\]\):hover,\s*\.can-hover\s+\.btn\.btn-primary:not\(:disabled\):not\(\[aria-disabled="true"\]\):hover\s*\{/
      );
      expect(btnPrimaryHover).not.toBeNull();
      const btnDisabled = parseRuleProps(
        tokensCss,
        /\.btn:disabled,\s*\.btn\[aria-disabled="true"\],\s*button\.btn:disabled,\s*button\.btn\[aria-disabled="true"\]\s*\{/
      );
      expect(btnDisabled).toMatchObject({
        cursor: "not-allowed",
      });

      for (const [mode, map] of [
        ["light", lightTheme],
        ["dark", darkTheme],
      ]) {
        const fg = resolveCssColorExpr(btnPrimary.color, map);
        const bg = resolveCssColorExpr(btnPrimary["background-color"], map);
        const ratio = contrastRatio(fg, bg);
        expect(
          ratio,
          `.btn-primary (${mode}): ${fg} on ${bg} = ${ratio.toFixed(2)}:1`
        ).toBeGreaterThanOrEqual(4.5);

        const hoverFg = resolveCssColorExpr(btnPrimaryHover.color, map);
        const hoverBg = resolveCssColorExpr(
          btnPrimaryHover["background-color"],
          map
        );
        const hoverRatio = contrastRatio(hoverFg, hoverBg);
        expect(
          hoverRatio,
          `.btn-primary:hover (${mode}): ${hoverFg} on ${hoverBg} = ${hoverRatio.toFixed(2)}:1`
        ).toBeGreaterThanOrEqual(4.5);
      }

      const centralizedMatrixRules = [
        { name: ".status-n-a", re: /\.status-n-a\s*\{/ },
        {
          name: ".clinical-soa-matrix th.arm-header",
          re: /\.clinical-soa-matrix\s+th\.arm-header\s*\{/,
        },
      ];
      for (const { name, re } of centralizedMatrixRules) {
        const props = parseRuleProps(tokensCss, re);
        expect(
          props,
          `Centralized rule not found in tokens.css: ${name}`
        ).not.toBeNull();
        for (const [mode, map] of [
          ["light", lightTheme],
          ["dark", darkTheme],
        ]) {
          const fg = resolveCssColorExpr(props.color, map);
          const bg = resolveCssColorExpr(
            props["background-color"] ||
              props.background ||
              "var(--semantic-color-surface)",
            map
          );
          const ratio = contrastRatio(fg, bg);
          expect(
            ratio,
            `${name} (${mode}): ${fg} on ${bg} = ${ratio.toFixed(2)}:1`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }
    });
  });

  describe("Requirement 6: Tabular Numeral Alignment & Typography Tokens (ADR-2670 / ADR-2824)", () => {
    it("enforces --font-variant-numeric-tabular in tokens.css across tables, time, badges, and numeric/date controls while preserving coarse-pointer >=16px font-size and proportional textareas", () => {
      expect(lightTheme["--font-variant-numeric-tabular"]).toBe("tabular-nums");
      expect(
        resolveVar("--semantic-font-variant-numeric-tabular", lightTheme)
      ).toBe("tabular-nums");

      const globalTabularMatch = tokensCss.match(
        /table,\s*th,\s*td,\s*time,\s*\.tabular-nums,\s*\[data-tabular-nums\]:not\(\[data-tabular-nums="false"\]\),\s*\.clinical-table,\s*\.clinical-visit-matrix,\s*\.data-table\s*\{([\s\S]*?)\}/
      );
      expect(globalTabularMatch).not.toBeNull();
      expect(globalTabularMatch[1]).toContain(
        "font-variant-numeric: tabular-nums"
      );
      expect(globalTabularMatch[1]).toContain(
        "font-variant-numeric: var(--font-variant-numeric-tabular)"
      );

      for (const selectorFragment of [
        'input[type="number"]',
        'input[type="date"]',
        'input[type="datetime-local"]',
        'input[type="time"]',
        'input[type="tel"]',
        'input[type="range"]',
        'input[inputmode="numeric"]',
        'input[inputmode="decimal"]',
        "input.tabular-nums",
        "select.tabular-nums",
        'td input:not([type="checkbox"]):not([type="radio"])',
        "td select",
        ".clinical-input-control.tabular-nums",
        '.clinical-input-control[data-tabular-nums]:not([data-tabular-nums="false"])',
      ]) {
        expect(tokensCss).toContain(selectorFragment);
      }

      const badgeMatch = tokensCss.match(/\.clinical-badge\s*\{([\s\S]*?)\}/);
      expect(badgeMatch).not.toBeNull();
      expect(badgeMatch[1]).toContain("var(--font-variant-numeric-tabular)");

      const tokensCssNoComments = tokensCss.replace(/\/\*[\s\S]*?\*\//g, "");
      const tabularRuleBlocks =
        tokensCssNoComments.match(
          /[^{}]*\{[^{}]*font-variant-numeric:\s*tabular-nums[^{}]*\}/g
        ) || [];
      expect(tabularRuleBlocks.length).toBeGreaterThanOrEqual(3);
      for (const rule of tabularRuleBlocks) {
        const selectorPart = rule.slice(0, rule.indexOf("{"));
        expect(selectorPart).not.toMatch(/\btextarea\b/i);
      }

      const coarsePointerMatch = tokensCss.match(
        /@media\s*\(\s*pointer:\s*coarse\s*\)\s*\{([\s\S]*?\})\s*\}/
      );
      expect(coarsePointerMatch).not.toBeNull();
      expect(coarsePointerMatch[1]).toContain(
        "font-size: max(1rem, var(--font-size-md, 16px))"
      );

      const dataTableVue = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDataTable.vue"),
        "utf-8"
      );
      expect(dataTableVue).toContain("font-variant-numeric: tabular-nums");
    });

    it("scans packages/ui for zero font-variant-numeric: normal overrides and ClinicalInput tabular adoption", () => {
      const uiFiles = [
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".css", ".js"]),
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        path.join(uiDir, "index.js"),
      ];

      const overridingTabularNums = uiFiles
        .filter((file) =>
          /font-variant-numeric\s*:\s*normal\b|fontVariantNumeric\s*:\s*["'`]normal["'`]/.test(
            fs.readFileSync(file, "utf-8")
          )
        )
        .map((file) => path.relative(uiDir, file));
      expect(overridingTabularNums).toEqual([]);

      const clinicalInputSrc = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalInput.vue"),
        "utf-8"
      );
      expect(clinicalInputSrc).toContain(":data-tabular-nums=");
    });

    it("defines platform-first --font-mono, --semantic-font-mono, 12px --font-size-2xs, and .font-mono/.numeric utilities (ADR-2824)", () => {
      expect(lightTheme["--font-mono"]).toBeDefined();
      const monoParts = lightTheme["--font-mono"]
        .split(",")
        .map((part) => part.trim().replace(/^['"]|['"]$/g, ""));
      expect(monoParts[0]).toBe("JetBrains Mono");
      expect(monoParts.indexOf("ui-monospace")).toBeGreaterThan(0);
      expect(monoParts[monoParts.length - 1]).toBe("monospace");
      expect(monoParts.indexOf("monospace")).toBeGreaterThan(
        monoParts.indexOf("JetBrains Mono")
      );

      expect(lightTheme["--semantic-font-mono"]).toBe("var(--font-mono)");
      expect(lightTheme["--font-size-2xs"]).toBe("12px");
      expect(resolveVar("--semantic-font-size-2xs", lightTheme)).toBe("12px");

      const fontMonoProps = parseRuleProps(tokensCss, /\.font-mono\s*\{/);
      expect(fontMonoProps).not.toBeNull();
      expect(fontMonoProps["font-family"]).toBe("var(--semantic-font-mono)");

      const numericProps = parseRuleProps(tokensCss, /\.numeric\s*\{/);
      expect(numericProps).not.toBeNull();
      expect(["tabular-nums", "var(--font-variant-numeric-tabular)"]).toContain(
        numericProps["font-variant-numeric"]
      );

      expect(lightTheme["--touch-target-min"]).toBe("48px");
      expect(resolveVar("--semantic-touch-target-min", lightTheme)).toBe(
        "48px"
      );
    });

    it("enforces zero sub-12px font-size rules and zero custom font-family stacks across packages/ui Vue and CSS files", () => {
      const ignoreTestDirs = new Set([
        "tests",
        "__tests__",
        "node_modules",
        "dist",
      ]);
      const uiVueFiles = walkFiles(
        path.join(uiDir, "src"),
        [".vue"],
        ignoreTestDirs
      ).filter((f) => !f.includes(".test.") && !f.includes(".spec."));
      const uiCssFiles = [
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        ...walkFiles(path.join(uiDir, "src"), [".css"], ignoreTestDirs),
      ];

      const allowedFontFamilies = new Set([
        "inherit",
        "var(--semantic-font-mono)",
        "var(--semantic-font-family)",
        "var(--font-sans)",
        "var(--font)",
        "var(--font-mono)",
      ]);

      const sub12pxViolations = [];
      const customFontStackViolations = [];

      for (const file of [...uiVueFiles, ...uiCssFiles]) {
        const rel = path.relative(uiDir, file);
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
  });

  describe("Requirement 7 & 8: Shared Overlay, Dropzone & Alert Primitives", () => {
    it("enforces prefers-reduced-motion, short-viewport dialog scrolling, and narrow footer wrapping on shared ClinicalModal and ClinicalDrawer surfaces", () => {
      const modalVue = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalModal.vue"),
        "utf-8"
      );
      const drawerVue = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDrawer.vue"),
        "utf-8"
      );

      expect(modalVue).toMatch(
        /@media\s*\(\s*prefers-reduced-motion:\s*reduce\s*\)/
      );
      expect(modalVue).toMatch(/@media\s*\(\s*max-height:\s*480px\s*\)/);
      expect(modalVue).toMatch(
        /\.modal-footer\s*\{[\s\S]*?flex-wrap:\s*wrap\s*;/
      );
      expect(drawerVue).toMatch(
        /@media\s*\(\s*prefers-reduced-motion:\s*reduce\s*\)/
      );
      expect(drawerVue).toContain("height: 100vh");
      expect(drawerVue).toContain("height: 100dvh");
      expect(drawerVue).toMatch(
        /\.clinical-drawer-body\s*\{[\s\S]*?min-height:\s*0\s*;/
      );
      expect(drawerVue).toMatch(/@media\s*\(\s*max-width:\s*480px\s*\)/);
      expect(drawerVue).toContain("max-height: 90dvh");
      expect(drawerVue).toMatch(/@media\s*\(\s*max-height:\s*540px\s*\)/);
      expect(drawerVue).not.toContain('name="subheader"');
    });

    it("eliminates all native alert(), confirm(), and prompt() calls and no-alert suppressions across packages/ui/src", async () => {
      const { parse } = await import("@babel/parser");
      const sourceFiles = walkFiles(path.join(uiDir, "src"), [
        ".js",
        ".ts",
        ".vue",
      ]).filter((f) => !f.endsWith(".d.ts"));

      const suppressedFiles = [];
      const nativeDialogCalls = [];
      const dialogNames = new Set(["alert", "confirm", "prompt"]);
      const globalReceivers = new Set(["window", "globalThis", "self"]);

      for (const file of sourceFiles) {
        const raw = fs.readFileSync(file, "utf-8");
        const rel = path.relative(uiDir, file);
        if (raw.includes("no-alert")) {
          suppressedFiles.push(rel);
        }
        for (const script of extractScripts(file, raw)) {
          const ast = parse(script, {
            sourceType: "module",
            plugins: ["typescript", "jsx"],
          });
          const localBindings = collectDeclaredFunctionsAndVars(ast.program);
          const walkAst = (node) => {
            if (!node || typeof node !== "object") return;
            if (node.type === "CallExpression") {
              const callee = node.callee;
              if (
                callee?.type === "Identifier" &&
                dialogNames.has(callee.name) &&
                !localBindings.has(callee.name)
              ) {
                nativeDialogCalls.push(
                  `${rel}:${node.loc?.start.line ?? 0} (${callee.name})`
                );
              } else if (
                callee?.type === "MemberExpression" &&
                callee.object?.type === "Identifier" &&
                globalReceivers.has(callee.object.name) &&
                callee.property?.type === "Identifier" &&
                dialogNames.has(callee.property.name)
              ) {
                nativeDialogCalls.push(
                  `${rel}:${node.loc?.start.line ?? 0} (${callee.object.name}.${callee.property.name})`
                );
              }
            }
            for (const key of Object.keys(node)) {
              if (key === "loc" || key === "comments") continue;
              const child = node[key];
              if (Array.isArray(child)) child.forEach(walkAst);
              else if (child && typeof child === "object") walkAst(child);
            }
          };
          walkAst(ast.program);
        }
      }

      expect(suppressedFiles).toEqual([]);
      expect(nativeDialogCalls).toEqual([]);
    });

    it("defines global .sr-only utility in tokens.css and implements ClinicalDropzone without role=button containers", () => {
      const srOnlyProps = parseRuleProps(tokensCss, /\.sr-only\s*\{/);
      expect(srOnlyProps).not.toBeNull();
      expect(srOnlyProps.position).toBe("absolute");
      expect(srOnlyProps.width).toBe("1px");
      expect(srOnlyProps.height).toBe("1px");
      expect(srOnlyProps.overflow).toBe("hidden");

      const dropzonePrimitive = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDropzone.vue"),
        "utf-8"
      );
      expect(dropzonePrimitive).not.toContain('role="button"');
    });
  });

  describe("Requirement 9 & 11: Standardized Badges, Grid Safety, Color Literals & Focus Handoff", () => {
    it("standardizes .clinical-badge at 0.75rem with tabular-nums and >= 4.5:1 light/dark contrast across all 8 GxP and readiness modifiers", () => {
      const baseBadge = parseRuleProps(tokensCss, /\.clinical-badge\s*\{/);
      expect(baseBadge).not.toBeNull();
      expect(baseBadge["font-size"]).toBe("0.75rem");
      expect(
        resolveCssColorExpr(baseBadge["font-variant-numeric"], lightTheme)
      ).toBe("tabular-nums");

      const modifiers = [
        "draft",
        "verified",
        "queried",
        "frozen",
        "signed",
        "locked",
        "warning",
        "error",
      ];

      for (const mod of modifiers) {
        const rule = parseRuleProps(
          tokensCss,
          new RegExp(`\\.clinical-badge--${mod}\\s*\\{`)
        );
        expect(rule, `Missing .clinical-badge--${mod}`).not.toBeNull();
        for (const [mode, map] of [
          ["light", lightTheme],
          ["dark", darkTheme],
        ]) {
          const fg = resolveCssColorExpr(rule.color, map);
          const bg = resolveCssColorExpr(rule["background-color"], map);
          const ratio = contrastRatio(fg, bg);
          expect(
            ratio,
            `.clinical-badge--${mod} (${mode}): ${fg} on ${bg} = ${ratio.toFixed(2)}:1`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }
    });

    it("enforces minmax(0, 1fr) responsive grid tracks, nested fieldset span resets, relative scroll wrappers, and clinical-input shrink safety (ADR-2663)", () => {
      const cleanResponsive = responsiveCss.replace(/\/\*[\s\S]*?\*\//g, "");

      expect(cleanResponsive).toMatch(
        /\.responsive-grid\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)/
      );
      expect(cleanResponsive).toMatch(
        /\.grid-layout-responsive\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)/
      );
      expect(cleanResponsive).toMatch(
        /\.grid-layout-responsive\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)\s+minmax\(0,\s*2fr\)/
      );
      expect(cleanResponsive).toMatch(
        /\.grid-2-responsive\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)/
      );
      expect(cleanResponsive).toMatch(
        /\.grid-asymmetric-responsive\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)/
      );
      expect(cleanResponsive).toMatch(
        /\.grid-asymmetric-responsive\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)\s+minmax\(0,\s*1\.2fr\)/
      );
      expect(cleanResponsive).toMatch(
        /@media\s*\(max-width:\s*1023px\)\s*\{\s*\.responsive-grid\s*>\s*\*,\s*\.responsive-grid\s+fieldset\s*>\s*\*\s*\{\s*grid-column:\s*span\s+1\s*\/\s*span\s+1\s*!important;/
      );
      expect(cleanResponsive).toMatch(
        /\.scrollable-table-wrapper\s*\{[^}]*position:\s*relative;/
      );

      expect(tokensCss).toMatch(
        /\.clinical-input,\s*\.clinical-radio-grid\s*\{[^}]*min-width:\s*0;/
      );
      expect(tokensCss).toMatch(
        /\.clinical-input\s+\.input-wrapper\s*\{[^}]*min-width:\s*0;/
      );
      expect(tokensCss).toMatch(/\.query-flag\s*\{\s*flex-shrink:\s*0;\s*\}/);
      expect(tokensCss).toMatch(
        /\.clinical-input\s+\.clinical-input-control\s*\{[^}]*min-width:\s*0;/
      );
    });

    it("provides paired >= 4.5:1 light and dark non-AI workflow and regulatory badge modifiers (.clinical-badge--candidate, --in-progress, --regulatory)", () => {
      for (const mod of ["candidate", "in-progress", "regulatory"]) {
        const rule = parseRuleProps(
          tokensCss,
          new RegExp(`\\.clinical-badge--${mod}\\s*\\{`)
        );
        expect(rule, `Missing .clinical-badge--${mod}`).not.toBeNull();
        for (const [mode, map] of [
          ["light", lightTheme],
          ["dark", darkTheme],
        ]) {
          const fg = resolveCssColorExpr(rule.color, map);
          const bg = resolveCssColorExpr(rule["background-color"], map);
          const ratio = contrastRatio(fg, bg);
          expect(
            ratio,
            `.clinical-badge--${mod} (${mode}): ${fg} on ${bg} = ${ratio.toFixed(2)}:1`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }
    });

    it("maintains zero hardcoded #hex, rgb(), rgba(), hsl(), or hsla() color literals across packages/ui/src", () => {
      const sourceFiles = [
        path.join(uiDir, "index.js"),
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".js", ".ts", ".css"]),
      ];
      expect(findHardcodedColorLiterals(sourceFiles, uiDir)).toEqual([]);
    });

    it("exports retry focus handoff helpers and coordinates ClinicalDropzone focus handoff (ADR-2676)", () => {
      expect(rootUi.handoffRetryFocus).toBeTypeOf("function");
      expect(rootUi.useRetryFocusHandoff).toBeTypeOf("function");

      const dropzoneSrc = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDropzone.vue"),
        "utf-8"
      );
      expect(dropzoneSrc).toContain("handoffFocus");
      expect(dropzoneSrc).toContain(".clinical-dropzone-browse-btn");
    });
  });

  describe("Requirement 13: >= 69 Canonical Semantic Text Pairs & VitePress Theme Bootstrap (ADR-2690)", () => {
    it("delivers >= 4.5:1 WCAG 2.2 AA contrast across >= 69 canonical semantic text/background pairs in light, dark, and auto-dark modes", () => {
      const surfaceTokens = [
        "--semantic-color-surface",
        "--semantic-color-surface-subtle",
        "--semantic-color-surface-muted",
      ];
      const textOnSurfaceTokens = [
        "--semantic-color-text",
        "--semantic-color-text-dark",
        "--semantic-color-text-body",
        "--semantic-color-text-muted",
        "--semantic-color-text-secondary",
        "--semantic-color-text-subtle",
        "--semantic-color-primary",
        "--semantic-color-primary-dark",
        "--semantic-color-accent",
        "--semantic-color-interactive-primary",
        "--semantic-color-interactive-primary-hover",
        "--semantic-color-interactive-brand",
        "--semantic-color-info",
        "--semantic-color-success",
        "--semantic-color-success-dark",
        "--semantic-color-warning",
        "--semantic-color-warning-text",
        "--semantic-color-warning-text-dark",
        "--semantic-color-error",
        "--semantic-color-error-dark",
        "--semantic-color-error-text-dark",
        "--semantic-color-error-text-deep",
        "--semantic-color-ai",
        "--semantic-color-ai-dark",
        "--semantic-color-teal-text",
        "--semantic-color-indigo-text",
        "--semantic-color-purple-text",
        "--semantic-color-orange-text",
        "--semantic-color-rose-text",
        "--semantic-color-pink-text",
      ];

      const canonicalPairs = [];
      for (const fg of textOnSurfaceTokens) {
        for (const bg of surfaceTokens) {
          canonicalPairs.push([fg, bg]);
        }
      }

      const pairedSurfaceAndSolidTokens = [
        ["--semantic-color-text-on-primary", "--semantic-color-primary"],
        ["--semantic-color-text-on-accent", "--semantic-color-accent"],
        ["--semantic-color-text-on-ai", "--semantic-color-ai"],
        ["--semantic-color-text-on-status", "--semantic-color-success"],
        ["--semantic-color-text-on-status", "--semantic-color-warning"],
        ["--semantic-color-text-on-status", "--semantic-color-error"],
        [
          "--semantic-color-text-on-solid",
          "--semantic-color-error-interactive",
        ],
        [
          "--semantic-color-text-on-solid",
          "--semantic-color-error-interactive-hover",
        ],
        [
          "--semantic-color-text-on-solid",
          "--semantic-color-success-interactive",
        ],
        ["--semantic-color-text-on-solid", "--semantic-color-warning-action"],
        ["--semantic-color-text-on-solid", "--semantic-color-wallet-start"],
        ["--semantic-color-text-on-solid", "--semantic-color-wallet-end"],
        ["--semantic-color-info", "--semantic-color-info-bg"],
        ["--semantic-color-info", "--semantic-color-info-bg-soft"],
        ["--semantic-color-info", "--semantic-color-info-light"],
        ["--semantic-color-success", "--semantic-color-success-bg"],
        ["--semantic-color-success", "--semantic-color-success-bg-soft"],
        ["--semantic-color-warning", "--semantic-color-warning-bg"],
        ["--semantic-color-warning", "--semantic-color-warning-bg-soft"],
        ["--semantic-color-warning", "--semantic-color-warning-bg-light"],
        ["--semantic-color-error", "--semantic-color-error-bg"],
        ["--semantic-color-error", "--semantic-color-error-bg-soft"],
        ["--semantic-color-error", "--semantic-color-error-bg-row"],
        ["--semantic-color-ai", "--semantic-color-ai-bg"],
        ["--semantic-color-ai-dark", "--semantic-color-ai-bg"],
        ["--semantic-badge-draft-text", "--semantic-badge-draft-bg"],
        ["--semantic-badge-verified-text", "--semantic-badge-verified-bg"],
        ["--semantic-badge-queried-text", "--semantic-badge-queried-bg"],
        ["--semantic-badge-frozen-text", "--semantic-badge-frozen-bg"],
        ["--semantic-badge-signed-text", "--semantic-badge-signed-bg"],
        ["--semantic-badge-locked-text", "--semantic-badge-locked-bg"],
        ["--semantic-badge-warning-text", "--semantic-badge-warning-bg"],
        ["--semantic-badge-error-text", "--semantic-badge-error-bg"],
        ["--semantic-badge-unsaved-text", "--semantic-badge-unsaved-bg"],
        ["--semantic-badge-candidate-text", "--semantic-badge-candidate-bg"],
        [
          "--semantic-badge-in-progress-text",
          "--semantic-badge-in-progress-bg",
        ],
        ["--semantic-badge-regulatory-text", "--semantic-badge-regulatory-bg"],
        ["--semantic-color-teal-text", "--semantic-color-teal-bg"],
        ["--semantic-color-indigo-text", "--semantic-color-indigo-bg"],
        ["--semantic-color-purple-text", "--semantic-color-purple-bg"],
        ["--semantic-color-orange-text", "--semantic-color-orange-bg"],
        ["--semantic-color-rose-text", "--semantic-color-rose-bg"],
        ["--semantic-color-pink-text", "--semantic-color-pink-bg"],
        ["--semantic-color-text-inverse", "--semantic-color-surface-inverse"],
        [
          "--semantic-color-text-inverse-muted",
          "--semantic-color-surface-inverse",
        ],
        ["--semantic-color-accent-inverse", "--semantic-color-surface-inverse"],
        [
          "--semantic-color-emerald-inverse-text",
          "--semantic-color-surface-inverse",
        ],
      ];

      canonicalPairs.push(...pairedSurfaceAndSolidTokens);
      expect(canonicalPairs.length).toBeGreaterThanOrEqual(69);

      for (const [modeName, themeMap] of [
        ["light", lightTheme],
        ["dark", darkTheme],
        ["auto-dark", autoDarkTheme],
      ]) {
        for (const [fgToken, bgToken] of canonicalPairs) {
          const fgHex = resolveVar(fgToken, themeMap);
          const bgHex = resolveVar(bgToken, themeMap);
          expect(fgHex, `${modeName} ${fgToken} must resolve`).toBeTruthy();
          expect(bgHex, `${modeName} ${bgToken} must resolve`).toBeTruthy();
          const ratio = contrastRatio(fgHex, bgHex);
          expect(
            ratio,
            `${modeName} ${fgToken} (${fgHex}) on ${bgToken} (${bgHex}) = ${ratio.toFixed(2)}:1 (< 4.5:1)`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }
    });

    it("wires shared theme bootstrap helpers into VitePress theme", () => {
      const vitepressTheme = fs.readFileSync(
        path.join(repoRoot, "docs/.vitepress/theme/index.js"),
        "utf-8"
      );
      expect(vitepressTheme).toContain("bootstrapTheme");
      expect(vitepressTheme).toContain("subscribeThemeSync");
      expect(vitepressTheme).toContain("readStoredThemePreference");
    });
  });

  describe("ADR-2679 Centralized Lucide Icons & Zero-Emoji Guardrails", () => {
    it("eliminates Unicode emojis and makeLucideIcon across packages/ui, packages/demo-fixtures, and VitePress theme", () => {
      const scopes = [
        "packages/ui",
        "packages/demo-fixtures",
        "docs/.vitepress/theme",
      ];
      const emojiRe =
        /\p{Extended_Pictographic}|\p{Regional_Indicator}|[#*0-9]\uFE0F?\u20E3|\u20E3/gu;
      const skipDirs = new Set([
        "node_modules",
        "dist",
        "coverage",
        "playwright-report",
        "test-results",
      ]);

      const emojiViolations = [];
      const helperViolations = [];
      for (const s of scopes) {
        for (const f of walkFiles(
          path.join(repoRoot, s),
          [
            ".vue",
            ".ts",
            ".js",
            ".mjs",
            ".cjs",
            ".css",
            ".html",
            ".svg",
            ".json",
          ],
          skipDirs
        )) {
          const rel = path.relative(repoRoot, f).split(path.sep).join("/");
          const text = fs.readFileSync(f, "utf8");
          emojiRe.lastIndex = 0;
          if (emojiRe.test(text)) emojiViolations.push(rel);
          if (
            rel !== "packages/ui/tests/design_system_harmony.test.js" &&
            text.includes("make" + "LucideIcon")
          ) {
            helperViolations.push(rel);
          }
        }
      }
      expect(emojiViolations).toEqual([]);
      expect(helperViolations).toEqual([]);
    });

    it("renders 1.75px stroke Lucide vectors via ClinicalIcon and renderClinicalIconSvg and throws on unknown names", async () => {
      const { createSSRApp, h } = await import("vue");
      const { renderToString } = await import("vue/server-renderer");

      expect(rootUi.CLINICAL_ICON_STROKE_WIDTH).toBe(1.75);
      expect(rootUi.CLINICAL_ICON_NAMES.length).toBe(
        rootUi.CLINICAL_SHELL_ICON_NAMES.length +
          rootUi.CLINICAL_ROUTE_ICON_NAMES.length
      );

      const rootDts = fs.readFileSync(path.join(uiDir, "index.d.ts"), "utf8");
      const iconsDts = fs.readFileSync(path.join(uiDir, "icons.d.ts"), "utf8");
      const dts = `${rootDts}\n${iconsDts}`;
      for (const iconName of rootUi.CLINICAL_ICON_NAMES) {
        expect(dts).toContain(`"${iconName}"`);
      }

      for (const [iconName, size] of [
        ["info", 16],
        ["shield-check", 20],
      ]) {
        const ssrHtml = await renderToString(
          createSSRApp({
            render: () => h(rootUi.ClinicalIcon, { name: iconName, size }),
          })
        );
        expect(ssrHtml).toContain('stroke-width="1.75"');
        expect(ssrHtml).toContain('aria-hidden="true"');
        expect(ssrHtml).toContain('focusable="false"');
        expect(ssrHtml).toContain(`width="${size}"`);
        expect(ssrHtml).toContain(`height="${size}"`);

        const helperSvg = rootUi.renderClinicalIconSvg(iconName, { size });
        expect(helperSvg).toContain('stroke-width="1.75"');
        expect(helperSvg).toContain('aria-hidden="true"');
        expect(helperSvg).toContain('focusable="false"');
        expect(helperSvg).toContain(`width="${size}"`);
        expect(helperSvg).toContain(`height="${size}"`);
      }

      expect(() => rootUi.resolveClinicalIcon("not-a-valid-icon")).toThrow(
        /Unknown ClinicalIcon name/
      );
      expect(() =>
        rootUi.renderClinicalIconSvg("not-a-valid-icon", { size: 16 })
      ).toThrow(/Unknown ClinicalIcon name/);
    });
  });

  describe("Scroll Wrappers, ClinicalDataTable Sort Icons & Safe-Area / Dynamic Viewport Tokens", () => {
    it("requires position: relative (or sticky/absolute/fixed) on every scroll wrapper across packages/ui", () => {
      const overflowRe = /\boverflow(?:-x)?\s*:\s*(?:auto|scroll)\b/i;
      const posRe = /\bposition\s*:\s*(?:relative|sticky|absolute|fixed)\b/i;

      const files = [
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".css"]),
      ];

      const violations = [];
      for (const file of files) {
        const rel = path.relative(uiDir, file).split(path.sep).join("/");
        const raw = fs.readFileSync(file, "utf-8");
        const cssBlocks = file.endsWith(".css")
          ? [raw]
          : [...raw.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi)].map(
              (m) => m[1]
            );
        for (const css of cssBlocks) {
          walkCssRuleBlocks(css, ({ rawSelectorText, body }) => {
            if (overflowRe.test(body) && !posRe.test(body)) {
              violations.push(`${rel} (${rawSelectorText.trim()})`);
            }
          });
        }
        if (file.endsWith(".vue")) {
          for (const m of raw.matchAll(/\bstyle\s*=\s*"([^"]*)"/gi)) {
            if (overflowRe.test(m[1]) && !posRe.test(m[1])) {
              violations.push(`${rel} (inline style="${m[1]}")`);
            }
          }
        }
      }
      expect(violations).toEqual([]);

      expect(responsiveCss).toMatch(
        /@media\s*\(min-width:\s*481px\)\s*\{[\s\S]*?\.scrollable-table-wrapper\s+table\s*\{[\s\S]*?min-width:\s*600px/
      );
      expect(responsiveCss).toContain(
        ".scrollable-table-wrapper--matrix table"
      );
    });

    it("eliminates Unicode sort glyphs in ClinicalDataTable.vue and wires 16px 1.75px-stroke Lucide icons + 44px/48px targets", () => {
      const tableSfc = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDataTable.vue"),
        "utf-8"
      );
      expect(tableSfc).not.toMatch(/[\u2191\u2193\u2195\u21C5\u25B2-\u25BF]/);
      expect(tableSfc).toContain("ArrowUpDown");
      expect(tableSfc).toContain("ArrowUp");
      expect(tableSfc).toContain("ArrowDown");
      expect(tableSfc).toContain(':stroke-width="CLINICAL_ICON_STROKE_WIDTH"');
      expect(tableSfc).toContain("ClinicalRecordCard");
      expect(tableSfc).toMatch(/\.sort-button\s*\{[\s\S]*?min-height:\s*44px/);
      expect(tableSfc).toMatch(
        /\.pagination-btn\s*\{[\s\S]*?min-height:\s*44px/
      );
      expect(tableSfc).toContain("48px");
    });

    it("defines safe-area inset tokens and dvh overlay tokens with vh fallbacks in tokens.css and responsive.css", () => {
      for (const token of [
        "--safe-area-inset-top",
        "--safe-area-inset-right",
        "--safe-area-inset-bottom",
        "--safe-area-inset-left",
      ]) {
        expect(tokensCss).toContain(token);
      }
      expect(responsiveCss).toContain("--overlay-height-full: 100vh;");
      expect(responsiveCss).toContain("--overlay-height-full: 100dvh;");
      expect(responsiveCss).toContain("--overlay-max-height: 90vh;");
      expect(responsiveCss).toContain("--overlay-max-height: 90dvh;");
      expect(responsiveCss).toContain("--overlay-sheet-max-height: 90vh;");
      expect(responsiveCss).toContain("--overlay-sheet-max-height: 90dvh;");
    });
  });
});
