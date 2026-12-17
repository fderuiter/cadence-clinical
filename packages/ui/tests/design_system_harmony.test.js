import { describe, it, expect } from "vitest";
import fs from "fs";
import path from "path";
import * as rootUi from "../index.js";

const uiDir = path.resolve(__dirname, "..");
const repoRoot = path.resolve(uiDir, "../..");
const webSrcDir = path.join(repoRoot, "apps/web/src");
const portalSrcDir = path.join(repoRoot, "apps/subject-portal/src");
const docsComponentsDir = path.join(repoRoot, "docs/components");

const EXPECTED_SHARED_COMPONENTS = [
  "ClinicalAnchorLink",
  "ClinicalBreadcrumbs",
  "ClinicalContextBar",
  "ClinicalDataTable",
  "ClinicalDrawer",
  "ClinicalDropzone",
  "ClinicalExplanation",
  "ClinicalFieldLayout",
  "ClinicalFormField",
  "ClinicalGatedAction",
  "ClinicalGovernanceBanner",
  "ClinicalIcon",
  "ClinicalIconButton",
  "ClinicalInput",
  "ClinicalLookupInput",
  "ClinicalModal",
  "ClinicalPopover",
  "ClinicalQueryFlag",
  "ClinicalQueryPanel",
  "ClinicalRadioGroup",
  "ClinicalRecordCard",
  "ClinicalSignatureModal",
  "ClinicalTabs",
  "ClinicalThemeToggle",
  "ClinicalTimestamp",
  "ClinicalToastHost",
  "EmptyState",
  "EntityLink",
  "MediaPlayer",
  "ModalErrorAlert",
  "SignOutConfirmModal",
];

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

function walkFiles(dir, extensions, ignoreDirs = new Set()) {
  const results = [];
  if (!fs.existsSync(dir)) return results;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    if (ignoreDirs.has(entry.name)) continue;
    const fullPath = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walkFiles(fullPath, extensions, ignoreDirs));
    } else if (extensions.some((ext) => entry.name.endsWith(ext))) {
      results.push(fullPath);
    }
  }
  return results;
}

function parseCssBlockVars(cssText, blockSelectorRegex) {
  const match = cssText.match(blockSelectorRegex);
  if (!match) return {};
  const startBrace = cssText.indexOf("{", match.index);
  let depth = 0;
  let endBrace = startBrace;
  for (let i = startBrace; i < cssText.length; i++) {
    if (cssText[i] === "{") depth++;
    else if (cssText[i] === "}") {
      depth--;
      if (depth === 0) {
        endBrace = i;
        break;
      }
    }
  }
  const body = cssText.slice(startBrace + 1, endBrace);
  const vars = {};
  const declRe = /(--[a-zA-Z0-9-]+)\s*:\s*([^;]+);/g;
  let m;
  while ((m = declRe.exec(body)) !== null) {
    vars[m[1]] = m[2].trim().replace(/\s+/g, " ");
  }
  return vars;
}

function resolveVar(name, themeMap, seen = new Set()) {
  if (seen.has(name)) {
    throw new Error(`Circular CSS variable reference for ${name}`);
  }
  const raw = themeMap[name];
  if (!raw) return null;
  const varMatch = raw.match(
    /^var\(\s*(--[a-zA-Z0-9-]+)(?:\s*,\s*([^)]+))?\)$/
  );
  if (varMatch) {
    const nextSeen = new Set(seen);
    nextSeen.add(name);
    return (
      resolveVar(varMatch[1], themeMap, nextSeen) ?? varMatch[2]?.trim() ?? null
    );
  }
  return raw;
}

function hexToRgb(hex) {
  const clean = hex.trim().replace(/^#/, "");
  const full =
    clean.length === 3
      ? clean
          .split("")
          .map((c) => c + c)
          .join("")
      : clean;
  if (!/^[0-9a-fA-F]{6}$/.test(full)) {
    throw new Error(`Unsupported hex color: ${hex}`);
  }
  return [
    parseInt(full.slice(0, 2), 16),
    parseInt(full.slice(2, 4), 16),
    parseInt(full.slice(4, 6), 16),
  ];
}

function relativeLuminance([r, g, b]) {
  const toLinear = (c) => {
    const s = c / 255;
    return s <= 0.04045 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  };
  const [R, G, B] = [toLinear(r), toLinear(g), toLinear(b)];
  return 0.2126 * R + 0.7152 * G + 0.0722 * B;
}

function contrastRatio(hexA, hexB) {
  const l1 = relativeLuminance(hexToRgb(hexA));
  const l2 = relativeLuminance(hexToRgb(hexB));
  const lighter = Math.max(l1, l2);
  const darker = Math.min(l1, l2);
  return (lighter + 0.05) / (darker + 0.05);
}

function extractVarUsagesWithoutFallback(text) {
  const usages = [];
  const marker = "var(--";
  let idx = 0;
  while ((idx = text.indexOf(marker, idx)) !== -1) {
    let pos = idx + 4; // starts at --
    let depth = 1;
    while (pos < text.length && depth > 0) {
      if (text[pos] === "(") depth++;
      else if (text[pos] === ")") depth--;
      pos++;
    }
    if (depth === 0) {
      const inner = text.slice(idx + 4, pos - 1).trim();
      if (!inner.includes(",")) {
        const varNameMatch = inner.match(/^(--[a-zA-Z0-9-]+)/);
        if (varNameMatch) {
          usages.push(varNameMatch[1]);
        }
      }
    }
    idx = pos;
  }
  return usages;
}

function parseRuleProps(cssText, selectorRegex) {
  const match = cssText.match(selectorRegex);
  if (!match) return null;
  const openBrace = cssText.indexOf("{", match.index);
  const closeBrace = cssText.indexOf("}", openBrace);
  const body = cssText.slice(openBrace + 1, closeBrace);
  const props = {};
  const declRe = /([a-zA-Z-]+)\s*:\s*([^;]+);/g;
  let m;
  while ((m = declRe.exec(body)) !== null) {
    props[m[1].trim()] = m[2].replace(/!important/g, "").trim();
  }
  return props;
}

function resolveCssColorExpr(expr, themeMap) {
  if (!expr) return null;
  if (expr.startsWith("#")) return expr;
  const varMatch = expr.match(
    /^var\(\s*(--[a-zA-Z0-9-]+)(?:\s*,\s*([^)]+))?\)$/
  );
  if (varMatch) {
    return resolveVar(varMatch[1], themeMap) ?? varMatch[2]?.trim() ?? null;
  }
  return expr;
}

describe("Design System Harmony, Exports, Token Resolution & WCAG AA Contrast", () => {
  describe("Requirement 1: Complete Root Package Exports & Type Definitions", () => {
    it(`exposes all ${EXPECTED_SHARED_COMPONENTS.length} shared Vue components from root index.js with zero unexported SFCs`, () => {
      const discoveredVueNames = walkFiles(path.join(uiDir, "src/components"), [
        ".vue",
      ])
        .map((f) => path.basename(f, ".vue"))
        .sort();

      expect(discoveredVueNames).toEqual(
        [...EXPECTED_SHARED_COMPONENTS].sort()
      );
      expect(EXPECTED_SHARED_COMPONENTS).toHaveLength(31);
      for (const name of EXPECTED_SHARED_COMPONENTS) {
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

    it(`declares complete TypeScript definitions for all ${EXPECTED_SHARED_COMPONENTS.length} components and helpers in index.d.ts`, () => {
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
      for (const componentName of EXPECTED_SHARED_COMPONENTS) {
        expect(dts).toMatch(
          new RegExp(`export (?:declare )?const ${componentName}:`)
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

  describe("Requirement 2: Documentation Package Naming & Zero Duplicated Controls", () => {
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

    it("retains zero duplicated EmptyState.vue, useFocusTrap.js, or useEscapeClose.js copies in apps/web", () => {
      const webFiles = walkFiles(webSrcDir, [".vue", ".js", ".ts"]);
      const forbiddenNames = new Set([
        "EmptyState.vue",
        "use2DGrid.js",
        "use2DGrid.ts",
        "useFocusTrap.js",
        "useFocusTrap.ts",
        "useEscapeClose.js",
        "useEscapeClose.ts",
      ]);
      const duplicates = webFiles.filter((f) =>
        forbiddenNames.has(path.basename(f))
      );
      expect(duplicates).toEqual([]);
    });
  });

  describe("Requirement 3 & Guardrails: Standardized Semantic Aliases & ADR-2166 / ADR-2635", () => {
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const responsiveCss = fs.readFileSync(
      path.join(uiDir, "responsive.css"),
      "utf-8"
    );
    const webStyleCss = fs.readFileSync(
      path.join(webSrcDir, "style.css"),
      "utf-8"
    );
    const portalStyleCss = fs.readFileSync(
      path.join(portalSrcDir, "style.css"),
      "utf-8"
    );

    it("centralizes shared :root semantic aliases, dark-mode mirrors, resets, focus outlines, and utilities in packages/ui", () => {
      const lightTokens = parseCssBlockVars(tokensCss, /:root\s*\{/);
      const darkTokens = parseCssBlockVars(
        tokensCss,
        /:root\[data-theme="dark"\][\s\S]*?\{/
      );
      const autoDarkMatch = tokensCss.match(
        /@media\s*\(prefers-color-scheme:\s*dark\)\s*\{[\s\S]*?:root\[data-theme="auto"\]\s*\{([\s\S]*?)\}/
      );
      expect(autoDarkMatch).not.toBeNull();
      const autoDarkBody = autoDarkMatch[1];

      const webAliases = parseCssBlockVars(webStyleCss, /:root\s*\{/);
      const portalAliases = parseCssBlockVars(portalStyleCss, /:root\s*\{/);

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
          lightTokens[alias],
          `tokens.css :root missing ${alias}`
        ).toBeDefined();
        expect(lightTokens[alias]).toMatch(/^var\(--semantic-/);
        if (alias !== "--font") {
          expect(
            darkTokens[alias],
            `tokens.css dark theme missing ${alias}`
          ).toBe(lightTokens[alias]);
          expect(autoDarkBody).toContain(`${alias}: ${lightTokens[alias]};`);
        }
        expect(
          webAliases[alias],
          `apps/web/src/style.css must not duplicate ${alias}`
        ).toBeUndefined();
        expect(
          portalAliases[alias],
          `apps/subject-portal/src/style.css must not duplicate ${alias}`
        ).toBeUndefined();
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

      for (const [label, css] of [
        ["apps/web/src/style.css", webStyleCss],
        ["apps/subject-portal/src/style.css", portalStyleCss],
      ]) {
        expect(css, `${label} must import tokens.css`).toContain(
          '@import "../../../packages/ui/tokens.css";'
        );
        expect(css, `${label} must import responsive.css`).toContain(
          '@import "../../../packages/ui/responsive.css";'
        );
        expect(css, `${label} must not duplicate * reset`).not.toMatch(
          /(?:^|\n)\*\s*\{/
        );
        expect(css, `${label} must not duplicate .form-actions`).not.toMatch(
          /\.form-actions\s*\{/
        );
        expect(css, `${label} must not duplicate .btn-primary`).not.toMatch(
          /(?:^|\n)\.btn-primary\s*\{/
        );
        expect(css, `${label} must not redeclare .touch-target`).not.toMatch(
          /\.(?:min-)?touch-target(?:-interactive)?\b/
        );
      }
    });

    it("preserves ADR-2166 runtime custom properties and 48px minimum touch targets", () => {
      const lightVars = parseCssBlockVars(tokensCss, /:root\s*\{/);
      expect(lightVars["--touch-target-min"]).toBe("48px");
      expect(lightVars["--semantic-touch-target-min"]).toBe(
        "var(--touch-target-min)"
      );
    });

    it("reserves --semantic-color-ai* exclusively for AI content and never workflow/validation states", () => {
      for (const css of [tokensCss, webStyleCss, portalStyleCss]) {
        const statusBlocks =
          css.match(
            /\.(status-[a-z-]+|validation-[a-z-]+|sync-badge|has-error|lookup-[a-z-]+)[^{]*\{[^}]*\}/g
          ) || [];
        for (const block of statusBlocks) {
          expect(block).not.toContain("--semantic-color-ai");
        }
      }

      const sourceFiles = [
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".css", ".js", ".ts"]),
        ...walkFiles(webSrcDir, [".vue", ".css", ".js", ".ts"]),
        ...walkFiles(portalSrcDir, [".vue", ".css", ".js", ".ts"]),
      ];
      const unauthorizedAiTokenFiles = [];
      for (const file of sourceFiles) {
        const rel = path.relative(repoRoot, file).split(path.sep).join("/");
        const isGovernedAi = rel.startsWith("apps/web/src/components/ai/");
        if (isGovernedAi) continue;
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
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const responsiveCss = fs.readFileSync(
      path.join(uiDir, "responsive.css"),
      "utf-8"
    );
    const webStyleCss = fs.readFileSync(
      path.join(webSrcDir, "style.css"),
      "utf-8"
    );
    const portalStyleCss = fs.readFileSync(
      path.join(portalSrcDir, "style.css"),
      "utf-8"
    );

    function collectDefinedVars(texts) {
      const defined = new Set();
      const defRe = /(--[a-zA-Z0-9-]+)\s*:/g;
      for (const text of texts) {
        let m;
        while ((m = defRe.exec(text)) !== null) {
          defined.add(m[1]);
        }
      }
      return defined;
    }

    it("reports zero unresolved CSS variable references across packages/ui", () => {
      const uiDefined = collectDefinedVars([tokensCss, responsiveCss]);
      const uiFiles = [
        path.join(uiDir, "index.js"),
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        ...walkFiles(path.join(uiDir, "src"), [".js", ".ts", ".vue", ".css"]),
      ];

      const unresolved = [];
      for (const file of uiFiles) {
        const content = fs.readFileSync(file, "utf-8");
        const localDefs = collectDefinedVars([content]);
        for (const varName of extractVarUsagesWithoutFallback(content)) {
          if (!uiDefined.has(varName) && !localDefs.has(varName)) {
            unresolved.push(`${path.relative(repoRoot, file)} -> ${varName}`);
          }
        }
      }
      expect(unresolved).toEqual([]);
    });

    it("reports zero unresolved CSS variable references across apps/subject-portal/src", () => {
      const portalDefined = collectDefinedVars([
        tokensCss,
        responsiveCss,
        portalStyleCss,
      ]);
      const portalFiles = walkFiles(portalSrcDir, [
        ".js",
        ".ts",
        ".vue",
        ".css",
      ]);

      const unresolved = [];
      for (const file of portalFiles) {
        const content = fs.readFileSync(file, "utf-8");
        const localDefs = collectDefinedVars([content]);
        for (const varName of extractVarUsagesWithoutFallback(content)) {
          if (!portalDefined.has(varName) && !localDefs.has(varName)) {
            unresolved.push(`${path.relative(repoRoot, file)} -> ${varName}`);
          }
        }
      }
      expect(unresolved).toEqual([]);
    });

    it("reports zero unresolved CSS variable references across apps/web/src", () => {
      const webDefined = collectDefinedVars([
        tokensCss,
        responsiveCss,
        webStyleCss,
      ]);
      const webFiles = walkFiles(webSrcDir, [".js", ".ts", ".vue", ".css"]);

      const unresolved = [];
      for (const file of webFiles) {
        const content = fs.readFileSync(file, "utf-8");
        const localDefs = collectDefinedVars([content]);
        for (const varName of extractVarUsagesWithoutFallback(content)) {
          if (!webDefined.has(varName) && !localDefs.has(varName)) {
            unresolved.push(`${path.relative(repoRoot, file)} -> ${varName}`);
          }
        }
      }
      expect(unresolved).toEqual([]);
    });
  });

  describe("Requirement 5 & 6: Paired Light/Dark Themes & >= 4.5:1 WCAG 2.1 AA Contrast", () => {
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const webStyleCss = fs.readFileSync(
      path.join(webSrcDir, "style.css"),
      "utf-8"
    );
    const portalStyleCss = fs.readFileSync(
      path.join(portalSrcDir, "style.css"),
      "utf-8"
    );

    const lightTheme = parseCssBlockVars(tokensCss, /:root\s*\{/);
    const darkThemeOverrides = parseCssBlockVars(
      tokensCss,
      /:root\[data-theme="dark"\][\s\S]*?\{/
    );
    const darkTheme = { ...lightTheme, ...darkThemeOverrides };

    const semanticContrastPairs = [
      // Core text roles on surfaces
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

      // Brand & interactive roles
      ["--semantic-color-primary", "--semantic-color-surface"],
      ["--semantic-color-primary", "--semantic-color-primary-light"],
      ["--semantic-color-text-on-primary", "--semantic-color-primary"],
      ["--semantic-color-primary-dark", "--semantic-color-surface"],
      ["--semantic-color-primary-dark", "--semantic-color-primary-light"],
      ["--semantic-color-accent", "--semantic-color-surface"],
      ["--semantic-color-accent", "--semantic-color-accent-bg"],
      ["--semantic-color-interactive-primary", "--semantic-color-surface"],
      ["--semantic-color-interactive-brand", "--semantic-color-surface"],

      // Validation, info, warning, success, error & AI badge/banner pairs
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

      // Solid action/badge pairs
      ["--semantic-color-text-on-solid", "--semantic-color-warning-dark"],
      ["--semantic-color-text-on-solid", "--semantic-color-warning-action"],
      [
        "--semantic-color-text-on-solid",
        "--semantic-color-success-interactive",
      ],
      ["--semantic-color-text-on-solid", "--semantic-color-success-accent"],
      ["--semantic-color-text-on-solid", "--semantic-color-wallet-start"],
      ["--semantic-color-text-on-solid", "--semantic-color-wallet-end"],

      // Categorical & GxP status / readiness badge pairs (ADR-2654)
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
      expect(Object.keys(darkThemeOverrides).length).toBeGreaterThan(30);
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

        // 1. Underline variant: >= 4.5:1 label & badge contrast, >= 3:1 active indicator contrast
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

        // 2. Pills variant: >= 4.5:1 label & badge contrast, >= 3:1 active pill contrast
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

        // 3. Segmented variant: >= 4.5:1 label contrast, >= 3:1 active segment vs track contrast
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

    it("achieves >= 4.5:1 WCAG AA contrast on centralized .btn-primary, portal .sync-badge, and clinician CRF designer badges/buttons", () => {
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

      const portalMapLight = {
        ...lightTheme,
        ...parseCssBlockVars(portalStyleCss, /:root\s*\{/),
      };
      const portalMapDark = {
        ...darkTheme,
        ...parseCssBlockVars(portalStyleCss, /:root\s*\{/),
      };

      const syncBadge = parseRuleProps(portalStyleCss, /\.sync-badge\s*\{/);
      expect(syncBadge).not.toBeNull();
      for (const [mode, map] of [
        ["light", portalMapLight],
        ["dark", portalMapDark],
      ]) {
        const fg = resolveCssColorExpr(syncBadge.color, map);
        const bg = resolveCssColorExpr(syncBadge["background-color"], map);
        expect(
          contrastRatio(fg, bg),
          `sync-badge ${mode}`
        ).toBeGreaterThanOrEqual(4.5);
      }

      const webMapLight = {
        ...lightTheme,
        ...parseCssBlockVars(webStyleCss, /:root\s*\{/),
      };
      const webMapDark = {
        ...darkTheme,
        ...parseCssBlockVars(webStyleCss, /:root\s*\{/),
      };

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
          ["light", webMapLight],
          ["dark", webMapDark],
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

      const formSectionVue = fs.readFileSync(
        path.join(webSrcDir, "components/crf/FormSectionContainer.vue"),
        "utf-8"
      );
      const canvasFieldVue = fs.readFileSync(
        path.join(webSrcDir, "components/crf/CanvasFieldWidget.vue"),
        "utf-8"
      );
      const scopedCrfRules = [
        {
          name: ".btn-add-field",
          source: formSectionVue,
          re: /\.btn-add-field\s*\{/,
        },
        {
          name: ".empty-dropzone-placeholder",
          source: formSectionVue,
          re: /\.empty-dropzone-placeholder\s*\{/,
        },
        {
          name: ".section-field-count",
          source: formSectionVue,
          re: /\.section-field-count\s*\{/,
        },
        {
          name: ".sdtm-tag-badge",
          source: canvasFieldVue,
          re: /\.sdtm-tag-badge\s*\{/,
        },
      ];

      for (const { name, source, re } of scopedCrfRules) {
        const props = parseRuleProps(source, re);
        expect(props, `Scoped CRF rule not found: ${name}`).not.toBeNull();
        for (const [mode, map] of [
          ["light", webMapLight],
          ["dark", webMapDark],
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

  describe("Requirement 6: Tabular Numeral Alignment Across Tokens, Form Controls, Readouts, & AST Lint (ADR-2670)", () => {
    it("enforces --font-variant-numeric-tabular in tokens.css across tables, time, badges, and numeric/date controls while preserving coarse-pointer >=16px font-size and proportional textareas", () => {
      const tokensCss = fs.readFileSync(
        path.join(uiDir, "tokens.css"),
        "utf-8"
      );
      const rootVars = parseCssBlockVars(tokensCss, /:root\s*\{/);
      expect(rootVars["--font-variant-numeric-tabular"]).toBe("tabular-nums");
      expect(
        resolveVar("--semantic-font-variant-numeric-tabular", rootVars)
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

      // Verify UA font reset override for numeric/date inputs, table controls, and clinical-input-control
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

      // Verify .clinical-badge applies tabular numerals
      const badgeMatch = tokensCss.match(/\.clinical-badge\s*\{([\s\S]*?)\}/);
      expect(badgeMatch).not.toBeNull();
      expect(badgeMatch[1]).toContain("var(--font-variant-numeric-tabular)");

      // Verify narrative <textarea> is never forced into tabular-nums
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

      // Verify touch viewports preserve >= 16px (1rem) font-size to prevent iOS auto-zoom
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

      const webStyleCss = fs.readFileSync(
        path.join(webSrcDir, "style.css"),
        "utf-8"
      );
      const portalStyleCss = fs.readFileSync(
        path.join(portalSrcDir, "style.css"),
        "utf-8"
      );
      expect(webStyleCss).toContain(
        '@import "../../../packages/ui/tokens.css"'
      );
      expect(portalStyleCss).toContain(
        '@import "../../../packages/ui/tokens.css"'
      );
    });

    it("scans all Vue, CSS, and JS files across packages/ui, apps/web, and apps/subject-portal for zero font-variant-numeric: normal overrides and full surface adoption", () => {
      const appVueFiles = [
        ...walkFiles(webSrcDir, [".vue"]),
        ...walkFiles(portalSrcDir, [".vue"]),
      ];
      const allFrontendFiles = [
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".css", ".js"]),
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        path.join(uiDir, "index.js"),
        ...walkFiles(webSrcDir, [".vue", ".css", ".js", ".ts"]),
        ...walkFiles(portalSrcDir, [".vue", ".css", ".js", ".ts"]),
      ];

      const allVueFiles = [
        ...walkFiles(path.join(uiDir, "src"), [".vue"]),
        ...appVueFiles,
      ];
      const tabularVueFiles = allVueFiles.filter((file) =>
        /<(?:table|ClinicalDataTable)[\s>]/.test(fs.readFileSync(file, "utf-8"))
      );
      expect(tabularVueFiles.length + 2).toBeGreaterThanOrEqual(52);

      // Scan ALL frontend files (not just <table> files) for forbidden normal overrides
      const overridingTabularNums = allFrontendFiles
        .filter((file) =>
          /font-variant-numeric\s*:\s*normal\b|fontVariantNumeric\s*:\s*["'`]normal["'`]/.test(
            fs.readFileSync(file, "utf-8")
          )
        )
        .map((file) => path.relative(repoRoot, file));
      expect(overridingTabularNums).toEqual([]);

      // Ensure app Vue components retain zero redundant <style scoped> table tabular-nums rules and zero empty <style> tags
      const redundantTableRuleFiles = [];
      const emptyStyleTagFiles = [];
      for (const file of appVueFiles) {
        const content = fs.readFileSync(file, "utf-8");
        if (/<style\b(?![^>]*\bsrc\s*=)[^>]*>\s*<\/style>/.test(content)) {
          emptyStyleTagFiles.push(path.relative(repoRoot, file));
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
                `${path.relative(repoRoot, file)} (${selector.replace(/\s+/g, " ")})`
              );
            }
          }
        }
      }
      expect(redundantTableRuleFiles).toEqual([]);
      expect(emptyStyleTagFiles).toEqual([]);

      // Verify key clinician web and subject portal surfaces adopt shared tabular tokens/classes
      const expectedAdoptions = [
        [
          path.join(uiDir, "src/components/clinical/ClinicalInput.vue"),
          ":data-tabular-nums=",
        ],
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
          path.join(
            webSrcDir,
            "components/clinical/SensorTelemetryConsole.vue"
          ),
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
        [
          path.join(portalSrcDir, "style.css"),
          "var(--font-variant-numeric-tabular)",
        ],
        [
          path.join(portalSrcDir, "widgets/clinical-fields.js"),
          "var(--font-variant-numeric-tabular)",
        ],
        [path.join(portalSrcDir, "views/ComplianceView.vue"), "tabular-nums"],
        [path.join(portalSrcDir, "components/SyncDrawer.vue"), "tabular-nums"],
        [
          path.join(portalSrcDir, "components/PortalHeader.vue"),
          "tabular-nums",
        ],
        [path.join(portalSrcDir, "views/WalletView.vue"), "tabular-nums"],
      ];
      for (const [filePath, needle] of expectedAdoptions) {
        expect(
          fs.readFileSync(filePath, "utf-8"),
          `${path.relative(repoRoot, filePath)} must contain ${needle}`
        ).toContain(needle);
      }
    });

    it("enforces custom-vue/require-tabular-nums across numeric controls, countdowns, badges, KPIs, and CSS overrides via ESLint AST checks", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const violatingVue = await eslint.lintText(
        `<template>
  <div class="synthetic-panel">
    <label for="dose-input">Dose</label>
    <input id="dose-input" v-model.number="dose" type="text" />
    <label for="cohort-select">Cohort</label>
    <select id="cohort-select" v-model.number="cohort">
      <option :value="1">Cohort 1</option>
    </select>
    <ClinicalInput id="VS.SYSBP" v-model="sysbp" label="Systolic BP" type="numeric" :tabular-nums="false" />
    <span class="sla-timer">{{ remainingSeconds }}s</span>
    <span class="badge-unread">{{ unreadCount }}</span>
    <div id="wallet-balance-amount">\${{ balanceAmount.toFixed(2) }}</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalInput } from "ui";
const dose = ref(10);
const cohort = ref(1);
const sysbp = ref(120);
const remainingSeconds = ref(42);
const unreadCount = ref(5);
const balanceAmount = ref(125);
</script>
<style scoped>
.synthetic-panel {
  font-variant-numeric: normal;
}
</style>
`,
        {
          filePath: path.join(
            webSrcDir,
            "views/__SyntheticTabularViolations.vue"
          ),
        }
      );

      const violationMessages = violatingVue[0].messages.filter(
        (m) => m.ruleId === "custom-vue/require-tabular-nums"
      );
      expect(violationMessages.length).toBeGreaterThanOrEqual(7);

      const violatingJs = await eslint.lintText(
        `export function buildStyle() {
  return "font-variant-numeric: normal; color: inherit;";
}
`,
        {
          filePath: path.join(
            portalSrcDir,
            "widgets/__syntheticTabularViolation.js"
          ),
        }
      );
      expect(
        violatingJs[0].messages.some(
          (m) => m.ruleId === "custom-vue/require-tabular-nums"
        )
      ).toBe(true);

      const compliantVue = await eslint.lintText(
        `<template>
  <div class="synthetic-panel">
    <label for="dose-input">Dose</label>
    <input id="dose-input" v-model.number="dose" type="number" />
    <label for="cohort-select">Cohort</label>
    <select id="cohort-select" v-model.number="cohort" class="tabular-nums">
      <option :value="1">Cohort 1</option>
    </select>
    <ClinicalInput id="VS.SYSBP" v-model="sysbp" label="Systolic BP" type="numeric" />
    <time class="sla-timer">{{ remainingSeconds }}s</time>
    <span class="badge-unread tabular-nums">{{ unreadCount }}</span>
    <div id="wallet-balance-amount" class="tabular-nums">\${{ balanceAmount.toFixed(2) }}</div>
    <p class="prose-note">
      Participants whose cumulative stipends reach \${{ thresholdAmount.toFixed(2) }} within a calendar year receive IRS Form 1099-MISC documentation.
    </p>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalInput } from "ui";
const dose = ref(10);
const cohort = ref(1);
const sysbp = ref(120);
const remainingSeconds = ref(42);
const unreadCount = ref(5);
const balanceAmount = ref(125);
const thresholdAmount = ref(600);
</script>
`,
        {
          filePath: path.join(
            webSrcDir,
            "views/__SyntheticTabularCompliant.vue"
          ),
        }
      );

      const compliantErrors = compliantVue[0].messages.filter(
        (m) => m.ruleId === "custom-vue/require-tabular-nums"
      );
      expect(compliantErrors).toEqual([]);
    });

    it("defines platform-first --font-mono, --semantic-font-mono, 12px --font-size-2xs, .font-mono/.numeric utilities, and aligned body rules (ADR-2824)", () => {
      const tokensCss = fs.readFileSync(
        path.join(uiDir, "tokens.css"),
        "utf-8"
      );
      const rootVars = parseCssBlockVars(tokensCss, /:root\s*\{/);

      expect(rootVars["--font-mono"]).toBeDefined();
      const monoParts = rootVars["--font-mono"]
        .split(",")
        .map((part) => part.trim().replace(/^['"]|['"]$/g, ""));
      expect(monoParts[0]).toBe("JetBrains Mono");
      expect(monoParts.indexOf("ui-monospace")).toBeGreaterThan(0);
      expect(monoParts[monoParts.length - 1]).toBe("monospace");
      expect(monoParts.indexOf("monospace")).toBeGreaterThan(
        monoParts.indexOf("JetBrains Mono")
      );

      expect(rootVars["--semantic-font-mono"]).toBe("var(--font-mono)");
      expect(rootVars["--font-size-2xs"]).toBe("12px");
      expect(resolveVar("--semantic-font-size-2xs", rootVars)).toBe("12px");

      const fontMonoProps = parseRuleProps(tokensCss, /\.font-mono\s*\{/);
      expect(fontMonoProps).not.toBeNull();
      expect(fontMonoProps["font-family"]).toBe("var(--semantic-font-mono)");

      const numericProps = parseRuleProps(tokensCss, /\.numeric\s*\{/);
      expect(numericProps).not.toBeNull();
      expect(["tabular-nums", "var(--font-variant-numeric-tabular)"]).toContain(
        numericProps["font-variant-numeric"]
      );

      const webStyleCss = fs.readFileSync(
        path.join(webSrcDir, "style.css"),
        "utf-8"
      );
      const portalStyleCss = fs.readFileSync(
        path.join(portalSrcDir, "style.css"),
        "utf-8"
      );
      const webBody = parseRuleProps(webStyleCss, /(?:^|\n)body\s*\{/);
      const portalBody = parseRuleProps(portalStyleCss, /(?:^|\n)body\s*\{/);
      expect(webBody["font-family"]).toBe("var(--semantic-font-family)");
      expect(portalBody["font-family"]).toBe("var(--semantic-font-family)");
      expect(webBody["font-feature-settings"]).toContain('"cv05" 1');
      expect(webBody["font-feature-settings"]).toContain('"cv08" 1');
      expect(portalBody["font-feature-settings"]).toContain('"cv05" 1');
      expect(portalBody["font-feature-settings"]).toContain('"cv08" 1');
      expect(portalBody["font-size"]).toContain("--semantic-font-size-md");

      expect(rootVars["--touch-target-min"]).toBe("48px");
      expect(resolveVar("--semantic-touch-target-min", rootVars)).toBe("48px");
    });

    it("enforces zero sub-12px font-size rules and zero custom font-family stacks across ALL non-test Vue and CSS files", () => {
      const ignoreTestDirs = new Set([
        "tests",
        "__tests__",
        "node_modules",
        "dist",
        "playwright-report",
        "test-results",
      ]);
      const allVueFiles = [
        ...walkFiles(path.join(uiDir, "src"), [".vue"], ignoreTestDirs),
        ...walkFiles(webSrcDir, [".vue"], ignoreTestDirs),
        ...walkFiles(portalSrcDir, [".vue"], ignoreTestDirs),
      ].filter((f) => !f.includes(".test.") && !f.includes(".spec."));
      const allCssFiles = [
        path.join(uiDir, "tokens.css"),
        path.join(uiDir, "responsive.css"),
        ...walkFiles(path.join(uiDir, "src"), [".css"], ignoreTestDirs),
        ...walkFiles(webSrcDir, [".css"], ignoreTestDirs),
        ...walkFiles(portalSrcDir, [".css"], ignoreTestDirs),
      ];

      const nonTableVueFiles = allVueFiles.filter(
        (file) => !/<table[\s>]/.test(fs.readFileSync(file, "utf-8"))
      );
      expect(allVueFiles.length).toBeGreaterThanOrEqual(200);
      expect(nonTableVueFiles.length).toBeGreaterThanOrEqual(140);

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

      for (const file of [...allVueFiles, ...allCssFiles]) {
        const rel = path.relative(repoRoot, file);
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

    it("applies --semantic-font-mono and tabular-nums across non-table clinical & subject-portal views while preserving fixed DOM IDs", () => {
      const requiredTypographyTargets = [
        {
          file: path.join(webSrcDir, "components/canvas/StudyCanvasTopbar.vue"),
          monoSelectors: ["#zoom-study", "#zoom-participant"],
          tabularSelectors: [],
        },
        {
          file: path.join(
            webSrcDir,
            "components/canvas/StudyDirectoryPanel.vue"
          ),
          monoSelectors: [".study-card-code"],
          tabularSelectors: [".directory-status", ".study-card-sponsor"],
        },
        {
          file: path.join(
            webSrcDir,
            "components/canvas/ParticipantsSection.vue"
          ),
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
          file: path.join(portalSrcDir, "views/WalletView.vue"),
          monoSelectors: [
            "#wallet-ach-account-mask",
            "#wallet-ach-routing-mask",
            "#wallet-virtual-card-mask",
          ],
          tabularSelectors: [
            "#wallet-balance-amount",
            "#wallet-lifetime-stipends",
            "#wallet-lifetime-reimbursements",
            "#wallet-lifetime-disbursements",
          ],
          preservedIds: [
            "wallet-balance-amount",
            "wallet-ach-account-mask",
            "wallet-ach-routing-mask",
            "wallet-virtual-card-mask",
            "wallet-recent-transactions",
          ],
        },
        {
          file: path.join(portalSrcDir, "components/ParticipantCard.vue"),
          monoSelectors: ["#session-subject-id"],
          tabularSelectors: ["#session-wallet-balance"],
        },
        {
          file: path.join(portalSrcDir, "components/SyncDrawer.vue"),
          monoSelectors: [".answer-value"],
          tabularSelectors: ["#sync-drawer-retry-countdown", ".item-time"],
          preservedIds: [
            "global-sync-drawer",
            "sync-drawer-retry-countdown",
            "btn-drawer-sync-now",
          ],
        },
        {
          file: path.join(portalSrcDir, "views/ComplianceView.vue"),
          monoSelectors: [],
          tabularSelectors: [
            "#compliance-rate-pct",
            "#compliance-completed-count",
            "#compliance-pending-count",
            "#compliance-overdue-count",
          ],
          preservedIds: [
            "compliance-rate-pct",
            "compliance-completed-count",
            "compliance-pending-count",
            "compliance-overdue-count",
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
          file: path.join(
            webSrcDir,
            "components/canvas/KernelLineagePanel.vue"
          ),
          monoSelectors: [".amendment-change code"],
          tabularSelectors: [".lineage-total", ".numeric"],
        },
        {
          file: path.join(webSrcDir, "views/TicketsView.vue"),
          monoSelectors: [".scope-filter-input", ".ref-tag"],
          tabularSelectors: [".stat-value", ".column-count", ".sla-mini-badge"],
        },
        {
          file: path.join(
            webSrcDir,
            "components/tickets/TicketDetailDrawer.vue"
          ),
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
          tabularSelectors: [
            ".stat-value",
            ".category-count",
            ".badge-version",
          ],
        },
      ];

      const readSfcStyleText = (filePath) => {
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
      };

      for (const target of requiredTypographyTargets) {
        const rel = path.relative(repoRoot, target.file);
        const content = fs.readFileSync(target.file, "utf-8");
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

        for (const domId of target.preservedIds || []) {
          expect(
            content,
            `Expected ${rel} to preserve fixed DOM ID #${domId}`
          ).toContain(`id="${domId}"`);
        }
      }
    });

    it("enforces custom-vue typography lint rules against sub-12px sizes, custom font stacks, and normal numeral overrides across .vue and .css", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const vueViolations = await eslint.lintText(
        `<template>
  <div style="font-size: 11px; font-family: monospace; font-variant-numeric: normal">SUBJ-001</div>
</template>
<style scoped>
.bad-badge {
  font-size: 0.7rem;
  font-family: ui-monospace, monospace;
  font-variant-numeric: normal;
}
</style>
`,
        {
          filePath: path.join(webSrcDir, "views/__SyntheticTypographyBad.vue"),
        }
      );
      const vueMsgs = vueViolations[0].messages;
      expect(
        vueMsgs.filter((m) => m.ruleId === "custom-vue/no-sub12px-font-size")
      ).toHaveLength(2);
      expect(
        vueMsgs.filter((m) => m.ruleId === "custom-vue/no-custom-font-stack")
      ).toHaveLength(2);
      expect(
        vueMsgs.filter((m) => m.ruleId === "custom-vue/require-tabular-nums")
      ).toHaveLength(2);

      const cssViolations = await eslint.lintText(
        `:root {
  --font-mono: monospace, "JetBrains Mono";
  --font-size-2xs: 11px;
}
.raw-code {
  font-family: Courier, monospace;
  font-variant-numeric: normal;
}
`,
        { filePath: path.join(uiDir, "tokens.css") }
      );
      const cssRuleIds = cssViolations[0].messages.map((m) => m.ruleId);
      expect(cssRuleIds).toContain("custom-vue/no-custom-font-stack");
      expect(cssRuleIds).toContain("custom-vue/no-sub12px-font-size");
      expect(cssRuleIds).toContain("custom-vue/require-tabular-nums");

      const compliantTypoVue = await eslint.lintText(
        `<template>
  <span class="subj-code">SUBJ-001</span>
</template>
<style scoped>
.subj-code {
  font-family: var(--semantic-font-mono);
  font-size: var(--font-size-2xs);
  font-variant-numeric: tabular-nums;
}
</style>
`,
        {
          filePath: path.join(webSrcDir, "views/__SyntheticTypographyGood.vue"),
        }
      );
      const typographyErrors = compliantTypoVue[0].messages.filter((m) =>
        [
          "custom-vue/no-sub12px-font-size",
          "custom-vue/no-custom-font-stack",
          "custom-vue/require-tabular-nums",
        ].includes(m.ruleId)
      );
      expect(typographyErrors).toEqual([]);
    });
  });

  describe("Requirement 7: Shared Clinical Overlay Primitives & AST Backdrop Guardrails (ADR-2545 / ADR-2653)", () => {
    const MIGRATED_WEB_OVERLAY_FILES = [
      "views/DocumentManagerView.vue",
      "components/clinical/ProtocolTrainingConsole.vue",
      "components/clinical/AdaptiveDoseEscalationConsole.vue",
      "components/clinical/CecAdjudicationConsole.vue",
      "components/clinical/CellGeneTherapyCocConsole.vue",
      "components/clinical/ClinicalGanttVisualizer.vue",
      "components/clinical/ClinicalLakehouseConsole.vue",
      "components/clinical/SensorTelemetryConsole.vue",
      "components/clinical/SsuGreenlightConsole.vue",
      "components/clinical/StatisticalComputingConsole.vue",
      "components/econsent/IcfSectionEditor.vue",
      "views/DataLockView.vue",
      "views/ParticipantWalletView.vue",
      "views/ICFBuilderView.vue",
      "views/NotificationsView.vue",
      "components/persona/CrcFormRenderer.vue",
      "components/persona/CraVerificationConsole.vue",
      "components/quality/RactMatrixViewer.vue",
      "views/QualityCockpitView.vue",
      "views/CtmsView.vue",
      "features/signatures/components/SignatureCaptureModal.vue",
      "components/tickets/TicketSignModal.vue",
      "components/ReasonModal.vue",
    ];

    const FORMERLY_SUPPRESSED_BACKDROP_FILES = [
      "views/DocumentManagerView.vue",
      "components/clinical/CecAdjudicationConsole.vue",
      "components/clinical/ClinicalGanttVisualizer.vue",
      "components/clinical/ClinicalLakehouseConsole.vue",
      "components/clinical/SensorTelemetryConsole.vue",
      "views/DataLockView.vue",
      "views/ParticipantWalletView.vue",
      "views/KnowledgeView.vue",
    ];

    it("migrates all 23 apps/web overlay & signature/reason components to ClinicalModal or ClinicalDrawer and removes all backdrop suppressions", () => {
      expect(MIGRATED_WEB_OVERLAY_FILES).toHaveLength(23);
      const rawModalMarkupRe =
        /<(?:div|section|aside)\b[^>]*class=["'][^"']*\b(?:modal-overlay|modal-backdrop)\b/i;

      for (const relPath of MIGRATED_WEB_OVERLAY_FILES) {
        const fullPath = path.join(webSrcDir, relPath);
        const content = fs.readFileSync(fullPath, "utf-8");
        expect(
          /\b(?:ClinicalModal|ClinicalDrawer|ClinicalSignatureModal)\b/.test(
            content
          ),
          `${relPath} must use ClinicalModal, ClinicalDrawer, or ClinicalSignatureModal from packages/ui`
        ).toBe(true);
        const templateOnly =
          content.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1] || "";
        expect(
          rawModalMarkupRe.test(templateOnly),
          `${relPath} must not render raw .modal-overlay or .modal-backdrop markup`
        ).toBe(false);
      }

      const backdropSuppressionRe =
        /eslint-disable[^\n]*(?:vuejs-accessibility\/click-events-have-key-events|vuejs-accessibility\/no-static-element-interactions)[\s\S]{0,240}?<(?:div|section|aside)\b[^>]*class=["'][^"']*(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)/i;

      for (const relPath of FORMERLY_SUPPRESSED_BACKDROP_FILES) {
        const content = fs.readFileSync(path.join(webSrcDir, relPath), "utf-8");
        expect(
          backdropSuppressionRe.test(content),
          `${relPath} must not contain vuejs-accessibility backdrop suppressions`
        ).toBe(false);
      }

      const appVueFiles = [
        ...walkFiles(webSrcDir, [".vue"]),
        ...walkFiles(portalSrcDir, [".vue"]),
      ];
      const violatingFiles = appVueFiles
        .filter((file) =>
          backdropSuppressionRe.test(fs.readFileSync(file, "utf-8"))
        )
        .map((file) => path.relative(repoRoot, file));
      expect(violatingFiles).toEqual([]);
    });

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

    it("migrates all 13 apps/web *Drawer.vue components onto ClinicalDrawer and shrinks LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST", () => {
      const webDrawerFiles = walkFiles(path.join(webSrcDir, "components"), [
        ".vue",
      ])
        .filter((f) => path.basename(f).endsWith("Drawer.vue"))
        .map((f) => path.relative(webSrcDir, f).split(path.sep).join("/"))
        .sort();

      expect(webDrawerFiles).toEqual([
        "components/ContextualHelpDrawer.vue",
        "components/OnboardingChecklistDrawer.vue",
        "components/SynonymImportDrawer.vue",
        "components/UpversioningImpactDrawer.vue",
        "components/auditor/BinderVerificationDrawer.vue",
        "components/canvas/RegisterPatientDrawer.vue",
        "components/clinical/BulkIpKitReconciliationDrawer.vue",
        "components/clinical/EhrReconciliationDrawer.vue",
        "components/clinical/UsdmConceptStagingDrawer.vue",
        "components/econsent/QuizTemplateDrawer.vue",
        "components/econsent/ReadabilityDrawer.vue",
        "components/etmf/BatchUploadDrawer.vue",
        "components/etmf/ExportJobDrawer.vue",
        "components/fileshare/ShareDrawer.vue",
        "components/tickets/TicketDetailDrawer.vue",
      ]);

      const rawOverlayDivRe =
        /<(?:div|section|aside)\b[^>]*class=["'][^"']*\b(?:drawer-overlay|drawer-backdrop|modal-backdrop|modal-overlay|item-inspection-overlay|citation-modal-backdrop)\b/i;

      for (const relPath of webDrawerFiles) {
        const content = fs.readFileSync(path.join(webSrcDir, relPath), "utf-8");
        expect(
          content,
          `${relPath} must render through <ClinicalDrawer`
        ).toContain("<ClinicalDrawer");
        const templateOnly =
          content.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1] || "";
        expect(
          rawOverlayDivRe.test(templateOnly),
          `${relPath} must not retain raw drawer/modal overlay containers`
        ).toBe(false);
      }

      const eslintConfig = fs.readFileSync(
        path.join(repoRoot, "eslint.config.mjs"),
        "utf-8"
      );
      expect(eslintConfig).not.toContain(
        "components/clinical/BulkIpKitReconciliationDrawer.vue"
      );
      expect(eslintConfig).not.toContain(
        "components/clinical/EhrReconciliationDrawer.vue"
      );
      expect(eslintConfig).not.toContain(
        "components/tickets/TicketDetailDrawer.vue"
      );
    });

    it("rejects raw .modal-overlay / .modal-backdrop divs (even with useFocusTrap) and vuejs-accessibility backdrop suppressions via custom-vue/no-raw-overlays in eslint.config.mjs", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const rawOverlayResults = await eslint.lintText(
        `<template>
  <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
  <div v-if="open" class="modal-overlay" @click.self="open = false">
    <div class="modal-card"><h3>Raw Dialog</h3></div>
  </div>
</template>
<script setup>
import { ref } from "vue";
const open = ref(true);
</script>
`,
        { filePath: path.join(webSrcDir, "views/__SyntheticRawOverlay.vue") }
      );

      const ruleIds = rawOverlayResults[0].messages.map((m) => m.ruleId);
      expect(
        ruleIds.filter((id) => id === "custom-vue/no-raw-overlays").length
      ).toBeGreaterThanOrEqual(2);

      const guardedRawModalProbes = [
        {
          filePath: path.join(
            webSrcDir,
            "features/signatures/components/SignatureCaptureModal.vue"
          ),
          code: `<template>
  <div v-if="open" class="modal-overlay" role="dialog" aria-modal="true" aria-label="Raw Signature">
    <div class="modal">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui";
const open = ref(true);
const modalRef = ref(null);
useFocusTrap(modalRef, { isOpen: open });
</script>
`,
        },
        {
          filePath: path.join(
            webSrcDir,
            "components/tickets/TicketSignModal.vue"
          ),
          code: `<template>
  <div v-if="open" class="modal-backdrop" role="presentation" @click.self="open = false">
    <div ref="modalRef" class="modal-dialog" role="dialog" aria-modal="true" aria-label="Raw Ticket Sign">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui";
const open = ref(true);
const modalRef = ref(null);
useFocusTrap(modalRef, { isOpen: open });
</script>
`,
        },
        {
          filePath: path.join(
            webSrcDir,
            "components/clinical/BulkIpKitReconciliationDrawer.vue"
          ),
          code: `<template>
  <div v-if="open" class="drawer-backdrop" role="presentation" @click.self="open = false">
    <aside ref="drawerRef" class="drawer-panel" role="dialog" aria-modal="true" aria-label="Raw Drawer">Body</aside>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui";
const open = ref(true);
const drawerRef = ref(null);
useFocusTrap(drawerRef, { isOpen: open });
</script>
`,
        },
        {
          filePath: path.join(webSrcDir, "components/ContextualHelpDrawer.vue"),
          code: `<template>
  <div v-if="open" class="drawer-overlay" role="presentation" @click.self="open = false">
    <aside ref="drawerRef" class="drawer-panel" role="dialog" aria-modal="true" aria-label="Raw Help Drawer">Body</aside>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui";
const open = ref(true);
const drawerRef = ref(null);
useFocusTrap(drawerRef, { isOpen: open });
</script>
`,
        },
      ];

      for (const probe of guardedRawModalProbes) {
        const [probeResult] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        const overlayErrors = probeResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-raw-overlays"
        );
        expect(
          overlayErrors.length,
          `Expected custom-vue/no-raw-overlays error on ${path.relative(repoRoot, probe.filePath)}`
        ).toBeGreaterThanOrEqual(1);
      }

      const compliantResults = await eslint.lintText(
        `<template>
  <ClinicalModal v-model="open" :teleport="false" title="Compliant Dialog">
    <p>Guarded modal content</p>
  </ClinicalModal>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalModal } from "ui";
const open = ref(true);
</script>
`,
        {
          filePath: path.join(
            webSrcDir,
            "views/__SyntheticCompliantOverlay.vue"
          ),
        }
      );

      const compliantErrors = compliantResults[0].messages.filter(
        (m) => m.ruleId === "custom-vue/no-raw-overlays"
      );
      expect(compliantErrors).toEqual([]);
    });

    it("eliminates all native alert(), confirm(), and prompt() calls and no-alert suppressions across web, subject-portal, and ui sources, and enforces no-alert: error across .js, .ts, and .vue", async () => {
      const { parse } = await import("@babel/parser");
      const { ESLint } = await import("eslint");

      const sourceFiles = [
        ...walkFiles(webSrcDir, [".js", ".ts", ".vue"]),
        ...walkFiles(portalSrcDir, [".js", ".ts", ".vue"]),
        ...walkFiles(path.join(uiDir, "src"), [".js", ".ts", ".vue"]),
      ];

      const suppressedFiles = [];
      const nativeDialogCalls = [];
      const dialogNames = new Set(["alert", "confirm", "prompt"]);
      const globalReceivers = new Set(["window", "globalThis", "self"]);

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

      for (const file of sourceFiles) {
        const raw = fs.readFileSync(file, "utf-8");
        const rel = path.relative(repoRoot, file);
        if (raw.includes("no-alert")) {
          suppressedFiles.push(rel);
        }
        for (const script of extractScripts(file, raw)) {
          const ast = parse(script, {
            sourceType: "module",
            plugins: ["typescript", "jsx"],
          });
          const localBindings = collectDeclaredFunctionsAndVars(ast.program);
          function walkAst(node) {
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
          }
          walkAst(ast.program);
        }
      }

      expect(suppressedFiles).toEqual([]);
      expect(nativeDialogCalls).toEqual([]);

      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const checkedConfigPaths = [
        "apps/web/src/composables/useConfirmDialog.js",
        "apps/web/src/stores/clinical.ts",
        "apps/web/src/components/clinical/LabGovernanceConsole.vue",
        "apps/web/src/views/RulesView.vue",
        "apps/web/src/views/MdrView.vue",
        "apps/web/src/views/EcrfView.vue",
        "apps/web/src/views/QualityCockpitView.vue",
        "apps/subject-portal/src/main.js",
        "packages/ui/src/components/clinical/ClinicalModal.vue",
      ];

      for (const relPath of checkedConfigPaths) {
        const resolvedConfig = await eslint.calculateConfigForFile(
          path.join(repoRoot, relPath)
        );
        const ruleConfig = resolvedConfig.rules?.["no-alert"];
        const severity = Array.isArray(ruleConfig) ? ruleConfig[0] : ruleConfig;
        expect(severity, `Expected no-alert: error (2) for ${relPath}`).toBe(2);
      }

      // Verify no-alert is enforced as severity 2 ("error") across .js, .ts, and .vue files via lintText
      const probes = [
        {
          filePath: path.join(webSrcDir, "composables/__SyntheticAlert.js"),
          code: 'export function run() {\n  window.confirm("Blocked?");\n}\n',
        },
        {
          filePath: path.join(webSrcDir, "stores/__SyntheticAlert.ts"),
          code: 'export function run(): void {\n  window.alert("Blocked!");\n}\n',
        },
        {
          filePath: path.join(webSrcDir, "views/__SyntheticAlert.vue"),
          code: '<template><button type="button" @click="ask">Ask</button></template>\n<script setup lang="ts">\nfunction ask() {\n  prompt("Reason?");\n}\n</script>\n',
        },
      ];

      for (const probe of probes) {
        const [result] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        const alertErrors = result.messages.filter(
          (m) => m.ruleId === "no-alert" && m.severity === 2
        );
        expect(
          alertErrors.length,
          `Expected no-alert error (severity 2) on ${path.relative(repoRoot, probe.filePath)}`
        ).toBe(1);
      }
    });
  });

  describe("Requirement 8: Shared Accessibility Primitives & Label-in-Name AST Gates (ADR-2822)", () => {
    it("defines global .sr-only utility in packages/ui/tokens.css and migrates all 5 upload dropzones onto ClinicalDropzone without role=button containers", () => {
      const tokensCss = fs.readFileSync(
        path.join(uiDir, "tokens.css"),
        "utf-8"
      );
      const srOnlyProps = parseRuleProps(tokensCss, /\.sr-only\s*\{/);
      expect(srOnlyProps).not.toBeNull();
      expect(srOnlyProps.position).toBe("absolute");
      expect(srOnlyProps.width).toBe("1px");
      expect(srOnlyProps.height).toBe("1px");
      expect(srOnlyProps.overflow).toBe("hidden");

      const dropzoneFiles = [
        path.join(webSrcDir, "components/etmf/BatchUploadDrawer.vue"),
        path.join(webSrcDir, "components/etmf/DocumentGrid.vue"),
        path.join(webSrcDir, "components/SynonymImportDrawer.vue"),
        path.join(
          webSrcDir,
          "components/clinical/CellGeneTherapyCocConsole.vue"
        ),
        path.join(portalSrcDir, "views/WalletView.vue"),
      ];

      for (const filePath of dropzoneFiles) {
        const content = fs.readFileSync(filePath, "utf-8");
        expect(
          content,
          `${path.relative(repoRoot, filePath)} must adopt ClinicalDropzone`
        ).toContain("ClinicalDropzone");
      }

      const dropzonePrimitive = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDropzone.vue"),
        "utf-8"
      );
      expect(dropzonePrimitive).not.toContain('role="button"');
    });

    it("rejects unlabeled glyph buttons (Vue & VitePress JS) and mismatched static aria-labels via custom-vue AST rules", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const unlabeledVueResults = await eslint.lintText(
        `<template>
  <div>
    <button type="button" title="Delete row">✕</button>
    <button type="button">{{ isOpen ? "▾" : "▸" }}</button>
    <button type="button" aria-label="Open Batch Document Upload Drawer"><ClinicalIcon name="upload" /> Batch Upload</button>
    <button type="button" aria-label="Switch User Persona / Role"><span>{{ activeLabel }}</span></button>
  </div>
</template>
<script setup>
import { ref } from "vue";
const isOpen = ref(false);
const activeLabel = ref("CRA Monitor");
</script>
`,
        {
          filePath: path.join(webSrcDir, "views/__SyntheticA11yViolations.vue"),
        }
      );

      const vueRuleIds = unlabeledVueResults[0].messages.map((m) => m.ruleId);
      expect(
        vueRuleIds.filter((id) => id === "custom-vue/no-unlabeled-glyph-button")
      ).toHaveLength(2);
      expect(
        vueRuleIds.filter((id) => id === "custom-vue/no-aria-label-mismatch")
      ).toHaveLength(2);

      const vitepressJsResults = await eslint.lintText(
        `export function mountToolbar() {
  const btnZoom = document.createElement("button");
  btnZoom.innerText = "+";
  return btnZoom;
}
`,
        {
          filePath: path.join(
            repoRoot,
            "docs/.vitepress/theme/__SyntheticToolbar.js"
          ),
        }
      );
      expect(vitepressJsResults[0].messages.map((m) => m.ruleId)).toContain(
        "custom-vue/no-unlabeled-glyph-button"
      );

      const compliantVueResults = await eslint.lintText(
        `<template>
  <div>
    <ClinicalIconButton label="Delete row 1">✕</ClinicalIconButton>
    <button type="button">Verify <span class="sr-only">Vital Signs</span></button>
    <button type="button" aria-label="Batch Upload — Open Batch Document Upload Drawer"><ClinicalIcon name="upload" /> Batch Upload</button>
  </div>
</template>
<script setup>
import { ClinicalIcon, ClinicalIconButton } from "ui";
</script>
`,
        { filePath: path.join(webSrcDir, "views/__SyntheticA11yCompliant.vue") }
      );
      const a11yErrors = compliantVueResults[0].messages.filter(
        (m) =>
          m.ruleId === "custom-vue/no-unlabeled-glyph-button" ||
          m.ruleId === "custom-vue/no-aria-label-mismatch"
      );
      expect(a11yErrors).toEqual([]);
    });

    it("bans vuejs-accessibility eslint-disable suppressions across packages/ui and live operational hub files via custom-vue/no-vuejs-a11y-suppression", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const suppressedHubResults = await eslint.lintText(
        `<template>
  <div>
    <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
    <div class="ticket-card" @click="open">Card</div>
  </div>
</template>
<script setup>
/* eslint-disable vuejs-accessibility/form-control-has-label */
const open = () => {};
</script>
`,
        {
          filePath: path.join(webSrcDir, "views/TicketsView.vue"),
        }
      );

      expect(
        suppressedHubResults[0].messages.filter(
          (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
        )
      ).toHaveLength(2);

      const suppressedUiResults = await eslint.lintText(
        `<template>
  <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
  <div @mousedown="drag">Viewport</div>
</template>
<script setup>
const drag = () => {};
</script>
`,
        {
          filePath: path.join(uiDir, "src/components/MediaPlayer.vue"),
        }
      );

      expect(
        suppressedUiResults[0].messages.filter(
          (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
        )
      ).toHaveLength(1);

      const cleanHubResults = await eslint.lintText(
        `<template>
  <button type="button" class="ticket-card" @click="open">Open Ticket</button>
</template>
<script setup>
const open = () => {};
</script>
`,
        {
          filePath: path.join(webSrcDir, "views/TicketsView.vue"),
        }
      );

      expect(
        cleanHubResults[0].messages.filter(
          (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
        )
      ).toEqual([]);
    });
  });

  describe("Requirement 9: Pruned Web Global Stylesheet, Standardized GxP Status Badges & AI Token Exclusivity (ADR-2654)", () => {
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const webStyleCss = fs.readFileSync(
      path.join(webSrcDir, "style.css"),
      "utf-8"
    );
    const lightTheme = parseCssBlockVars(tokensCss, /:root\s*\{/);
    const darkTheme = {
      ...lightTheme,
      ...parseCssBlockVars(tokensCss, /:root\[data-theme="dark"\][\s\S]*?\{/),
    };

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

    it("prunes !important declarations and colliding shell, modal, badge, and designer selectors from apps/web/src/style.css", () => {
      const cleanWebCss = webStyleCss.replace(/\/\*[\s\S]*?\*\//g, "");
      expect(cleanWebCss).not.toMatch(/!important\b/);

      const forbiddenSelectors = [
        /(?:^|\n)\s*\.app-header(?![-\w])/,
        /(?:^|\n)\s*\.modal(?:-overlay|-header|-title|-body|-footer)?(?![-\w])/,
        /(?:^|\n)\s*\.btn-close(?![-\w])/,
        /(?:^|\n)\s*\.badge(?:\.gxp)?\s*\{/,
        /(?:^|\n)\s*\.authoring-canvas-layout(?![-\w])/,
        /(?:^|\n)\s*\.clinical-visit-matrix(?![-\w])/,
        /(?:^|\n)\s*\.clinical-lookup-container(?![-\w])/,
      ];
      for (const re of forbiddenSelectors) {
        expect(cleanWebCss).not.toMatch(re);
      }

      // Skip link remains high-specificity and keyboard focusable without !important
      expect(cleanWebCss).toMatch(/\.skip-link\.skip-link:focus-visible/);
    });

    it("enforces custom-vue/no-misused-ai-tokens across .vue, .css, and .ts files while permitting governed AI components", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const violationProbes = [
        {
          filePath: path.join(webSrcDir, "views/__SyntheticNonAiView.vue"),
          code: `<template><span style="color: var(--semantic-color-ai)">Status</span></template>\n<style scoped>\n.pill { background: var(--semantic-color-ai-bg); }\n</style>\n`,
          expectedCount: 2,
        },
        {
          filePath: path.join(webSrcDir, "__SyntheticStyles.css"),
          code: `.lookup-candidate {\n  border-color: var(--semantic-color-ai-border);\n}\n`,
          expectedCount: 1,
        },
        {
          filePath: path.join(webSrcDir, "stores/__SyntheticStore.ts"),
          code: `export const BADGE_COLOR = "var(--semantic-color-ai)";\n`,
          expectedCount: 1,
        },
        {
          filePath: path.join(
            uiDir,
            "src/components/clinical/__SyntheticAiButton.vue"
          ),
          code: `<template><button type="button" class="ai-btn">Draft</button></template>\n<style scoped>\n.ai-btn { border-color: var(--semantic-color-ai-border); }\n</style>\n`,
          expectedCount: 1,
        },
      ];

      for (const probe of violationProbes) {
        const [res] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        const aiErrors = res.messages.filter(
          (m) =>
            m.ruleId === "custom-vue/no-misused-ai-tokens" && m.severity === 2
        );
        expect(
          aiErrors,
          `Expected ${probe.expectedCount} no-misused-ai-tokens error(s) for ${probe.filePath}`
        ).toHaveLength(probe.expectedCount);
      }

      const allowedProbes = [
        {
          filePath: path.join(webSrcDir, "components/ai/AiLabel.vue"),
          code: `<template><span class="ai-pill">AI-assisted</span></template>\n<style scoped>\n.ai-pill { background: var(--semantic-color-ai-bg); color: var(--semantic-color-ai); }\n</style>\n`,
        },
      ];

      for (const probe of allowedProbes) {
        const [res] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        const aiErrors = res.messages.filter(
          (m) => m.ruleId === "custom-vue/no-misused-ai-tokens"
        );
        expect(aiErrors).toEqual([]);
      }
    });

    it("enforces minmax(0, 1fr) responsive grid tracks, nested fieldset span resets, relative scroll wrappers, and clinical-input shrink safety (ADR-2663)", () => {
      const responsiveCss = fs.readFileSync(
        path.join(uiDir, "responsive.css"),
        "utf8"
      );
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

    it("enforces custom-vue/no-unscoped-clinical-tabs-css against unscoped list-class, tab-class, and active-tab-class selectors while permitting :deep(...) and variants", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const invalidCode = `<template>
  <ClinicalTabs
    v-model="active"
    :tabs="tabs"
    aria-label="Workspace sections"
    list-class="custom-tab-bar"
    :tab-class="['custom-tab-btn']"
    active-tab-class="is-selected-tab"
  />
</template>
<script setup>
import { ref } from "vue";
import { ClinicalTabs } from "ui";
const active = ref("a");
const tabs = [{ id: "a", label: "Alpha" }];
</script>
<style scoped>
.custom-tab-bar {
  display: flex;
}
.custom-tab-btn {
  padding: 8px;
}
@media (max-width: 768px) {
  .is-selected-tab {
    font-weight: 700;
  }
}
</style>
`;
      const [invalidResult] = await eslint.lintText(invalidCode, {
        filePath: path.join(webSrcDir, "views/__SyntheticTabsInvalid.vue"),
      });
      const unscopedErrors = invalidResult.messages.filter(
        (m) =>
          m.ruleId === "custom-vue/no-unscoped-clinical-tabs-css" &&
          m.severity === 2
      );
      expect(unscopedErrors).toHaveLength(3);

      const validDeepAndVariantCode = `<template>
  <div>
    <ClinicalTabs
      v-model="active"
      :tabs="tabs"
      variant="pills"
      overflow="scroll"
      aria-label="Primary tabs"
    />
    <ClinicalTabs
      v-model="active"
      :tabs="tabs"
      variant="underline"
      aria-label="Deep escaped tabs"
      list-class="escaped-tab-bar"
      tab-class="escaped-tab-btn"
    />
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalTabs } from "ui";
const active = ref("a");
const tabs = [{ id: "a", label: "Alpha" }];
</script>
<style scoped>
:deep(.escaped-tab-bar) {
  margin-bottom: 8px;
}
.wrapper :deep(.escaped-tab-btn:not(:disabled)) {
  letter-spacing: 0.01em;
}
</style>
`;
      const [validResult] = await eslint.lintText(validDeepAndVariantCode, {
        filePath: path.join(webSrcDir, "views/__SyntheticTabsValid.vue"),
      });
      expect(
        validResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-unscoped-clinical-tabs-css"
        )
      ).toEqual([]);
    });
  });

  describe("Requirement 10: Centralized CSS States, Live Clinical Hub Migrations & AST Ratchet Gates (ADR-2673)", () => {
    const MIGRATED_CLINICAL_HUB_FILES = [
      path.join(webSrcDir, "components/canvas/ParticipantsSection.vue"),
      path.join(webSrcDir, "components/canvas/SitesSection.vue"),
      path.join(webSrcDir, "components/canvas/AddParticipantForm.vue"),
      path.join(webSrcDir, "components/canvas/ProtocolVersionsSection.vue"),
      path.join(webSrcDir, "components/canvas/LocksSection.vue"),
      path.join(webSrcDir, "components/canvas/QueriesSection.vue"),
      path.join(webSrcDir, "components/clinical/CtmsGreenlightSection.vue"),
      path.join(webSrcDir, "components/clinical/CtmsMilestonesSection.vue"),
      path.join(webSrcDir, "components/clinical/CtmsMonitoringSection.vue"),
      path.join(webSrcDir, "components/clinical/CtmsDelegationSection.vue"),
      path.join(webSrcDir, "components/clinical/RtsmSupplySection.vue"),
      path.join(webSrcDir, "components/clinical/SiteActivationPanel.vue"),
      path.join(
        webSrcDir,
        "components/clinical/BulkIpKitReconciliationDrawer.vue"
      ),
      path.join(webSrcDir, "components/etmf/CraQcQueue.vue"),
      path.join(webSrcDir, "components/etmf/BatchUploadDrawer.vue"),
      path.join(webSrcDir, "views/DocumentsHubView.vue"),
      path.join(webSrcDir, "views/DocumentManagerView.vue"),
      path.join(webSrcDir, "views/TicketsView.vue"),
      path.join(webSrcDir, "components/tickets/TicketCreateModal.vue"),
      path.join(webSrcDir, "components/tickets/TicketSignModal.vue"),
      path.join(webSrcDir, "components/tickets/TicketDetailDrawer.vue"),
      path.join(webSrcDir, "components/ecrf/EcrfItemTable.vue"),
      path.join(webSrcDir, "components/ecrf/EcrfSignaturesSection.vue"),
      path.join(webSrcDir, "views/ObservationView.vue"),
      path.join(webSrcDir, "views/AuditView.vue"),
      path.join(portalSrcDir, "views/ComplianceView.vue"),
    ];

    it("migrates live Canvas, CTMS, eTMF, Documents, Tickets, and Compliance views onto ClinicalDataTable / ClinicalInput / ClinicalFieldLayout with zero raw tables", () => {
      for (const fullPath of MIGRATED_CLINICAL_HUB_FILES) {
        const rel = path.relative(repoRoot, fullPath);
        const content = fs.readFileSync(fullPath, "utf-8");
        expect(
          /\b(?:ClinicalDataTable|ClinicalFieldLayout|ClinicalInput)\b/.test(
            content
          ),
          `${rel} must adopt ClinicalDataTable, ClinicalFieldLayout, or ClinicalInput from packages/ui`
        ).toBe(true);
        const templateOnly =
          content.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1] || "";
        expect(
          /<table\b/i.test(templateOnly),
          `${rel} must not render raw <table> markup`
        ).toBe(false);
      }
    });

    it("enforces subject-portal focus outline lint, custom-vue/no-raw-clinical-table, and custom-vue/no-unguarded-button-state in ESLint", async () => {
      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      // 1. Subject portal focus lint rejects bare outline: none and accepts :focus:not(:focus-visible)
      const [portalBadCss] = await eslint.lintText(
        `.global-drawer {\n  outline: none;\n}\n`,
        { filePath: path.join(portalSrcDir, "__SyntheticPortalBad.css") }
      );
      expect(
        portalBadCss.messages.filter(
          (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
        )
      ).toHaveLength(1);

      const [portalGoodCss] = await eslint.lintText(
        `.global-drawer:focus:not(:focus-visible),\nh2[tabindex="-1"]:focus-visible {\n  outline: none;\n}\n`,
        { filePath: path.join(portalSrcDir, "__SyntheticPortalGood.css") }
      );
      expect(
        portalGoodCss.messages.filter(
          (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
        )
      ).toEqual([]);

      // 2. no-raw-clinical-table blocks raw <table> in migrated hubs while exempting 2D clinical matrices
      const rawTableSfc = `<template>
  <table>
    <thead><tr><th scope="col">ID</th></tr></thead>
    <tbody><tr><td>1</td></tr></tbody>
  </table>
</template>
`;
      const [migratedTableViolation] = await eslint.lintText(rawTableSfc, {
        filePath: path.join(webSrcDir, "components/canvas/SitesSection.vue"),
      });
      expect(
        migratedTableViolation.messages.filter(
          (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
        )
      ).toHaveLength(1);

      const [portalTableViolation] = await eslint.lintText(rawTableSfc, {
        filePath: path.join(portalSrcDir, "views/ComplianceView.vue"),
      });
      expect(
        portalTableViolation.messages.filter(
          (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
        )
      ).toHaveLength(1);

      const [exemptMatrixResult] = await eslint.lintText(rawTableSfc, {
        filePath: path.join(
          webSrcDir,
          "components/clinical/ClinicalSoAMatrix.vue"
        ),
      });
      expect(
        exemptMatrixResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
        )
      ).toEqual([]);

      // 3. no-unguarded-button-state flags untyped <button> and unguarded .btn*:hover while passing guarded buttons
      const [unguardedBtnResult] = await eslint.lintText(
        `<template>
  <button class="btn-submit" @click="save">Save</button>
</template>
<script setup>
const save = () => {};
</script>
<style scoped>
.btn-submit:hover {
  opacity: 0.9;
}
</style>
`,
        {
          filePath: path.join(webSrcDir, "views/__SyntheticUnguardedBtn.vue"),
        }
      );
      const btnViolations = unguardedBtnResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-unguarded-button-state"
      );
      expect(btnViolations).toHaveLength(2);

      const [guardedBtnResult] = await eslint.lintText(
        `<template>
  <button type="button" class="btn-submit" @click="save">Save</button>
</template>
<script setup>
const save = () => {};
</script>
<style scoped>
.btn-submit:not(:disabled):hover {
  opacity: 0.9;
}
</style>
`,
        {
          filePath: path.join(webSrcDir, "views/__SyntheticGuardedBtn.vue"),
        }
      );
      expect(
        guardedBtnResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-unguarded-button-state"
        )
      ).toEqual([]);
    });
  });

  describe("Requirement 11: Semantic Role Separation, Workflow/Regulatory Badges & Zero Hardcoded Color Literals (ADR-2675)", () => {
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const lightTheme = parseCssBlockVars(tokensCss, /:root\s*\{/);
    const darkTheme = {
      ...lightTheme,
      ...parseCssBlockVars(tokensCss, /:root\[data-theme="dark"\][\s\S]*?\{/),
    };

    it("separates neutral primary ink (--text-main) from interactive brand blue (--primary) on AppShell, StudyCanvasView, and Subject Portal root containers", () => {
      const appShell = fs.readFileSync(
        path.join(webSrcDir, "components/AppShell.vue"),
        "utf-8"
      );
      const studyCanvasPath = path.join(webSrcDir, "views/StudyCanvasView.vue");
      const studyCanvasRaw = fs.readFileSync(studyCanvasPath, "utf-8");
      const studyCanvasExternalCss = Array.from(
        studyCanvasRaw.matchAll(
          /<style\b[^>]*\bsrc=["']([^"']+)["'][^>]*><\/style>/gi
        ),
        (m) =>
          fs.readFileSync(
            path.resolve(path.dirname(studyCanvasPath), m[1]),
            "utf-8"
          )
      ).join("\n");
      const studyCanvas = `${studyCanvasRaw}\n${studyCanvasExternalCss}`;
      const portalStyle = fs.readFileSync(
        path.join(portalSrcDir, "style.css"),
        "utf-8"
      );

      const appShellRule = parseRuleProps(appShell, /\.app-shell\s*\{/);
      expect(appShellRule).not.toBeNull();
      expect(appShellRule.color).toBe("var(--text-main)");

      const canvasRule = parseRuleProps(studyCanvas, /\.canvas\s*\{/);
      expect(canvasRule).not.toBeNull();
      expect(canvasRule.color).toBe("var(--text-main)");

      expect(portalStyle).toMatch(
        /h1,\s*h2,\s*h3,\s*h4\s*\{[^}]*color:\s*var\(--text-main\)/s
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

    it("maintains zero hardcoded #hex, rgb(), rgba(), hsl(), or hsla() color literals across packages/ui/src, apps/web/src, and apps/subject-portal/src", () => {
      const sourceFiles = [
        path.join(uiDir, "index.js"),
        ...walkFiles(path.join(uiDir, "src"), [".vue", ".js", ".ts", ".css"]),
        ...walkFiles(webSrcDir, [".vue", ".js", ".ts", ".css"]),
        ...walkFiles(portalSrcDir, [".vue", ".js", ".ts", ".css"]),
      ];

      const extractScannableSegments = (filePath, raw) => {
        if (filePath.endsWith(".css")) {
          return [raw.replace(/\/\*[\s\S]*?\*\//g, "")];
        }
        if (filePath.endsWith(".vue")) {
          const segments = [];
          for (const m of raw.matchAll(
            /<script\b[^>]*>([\s\S]*?)<\/script>/gi
          )) {
            segments.push(
              m[1]
                .replace(/\/\*[\s\S]*?\*\//g, "")
                .replace(/(^|[^:])\/\/.*$/gm, "$1")
            );
          }
          for (const m of raw.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi)) {
            segments.push(m[1].replace(/\/\*[\s\S]*?\*\//g, ""));
          }
          const tplMatch = raw.match(/<template\b[^>]*>([\s\S]*)<\/template>/i);
          if (tplMatch) {
            const tpl = tplMatch[1].replace(/<!--[\s\S]*?-->/g, "");
            for (const tag of tpl.matchAll(/<[a-zA-Z][^>]*>/g)) {
              segments.push(tag[0]);
            }
          }
          return segments;
        }
        return [
          raw
            .replace(/\/\*[\s\S]*?\*\//g, "")
            .replace(/(^|[^:])\/\/.*$/gm, "$1"),
        ];
      };

      const violations = [];
      for (const filePath of sourceFiles) {
        const raw = fs.readFileSync(filePath, "utf-8");
        for (const content of extractScannableSegments(filePath, raw)) {
          if (/(?:rgba?|hsla?)\s*\(/i.test(content)) {
            violations.push(
              `${path.relative(repoRoot, filePath)}: rgb/hsl function`
            );
          }
          for (const m of content.matchAll(
            /#([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})(?![0-9a-zA-Z_-])/g
          )) {
            const idx = m.index ?? 0;
            const prevChar = idx > 0 ? content[idx - 1] : "";
            if (/[0-9a-zA-Z_$/-]/.test(prevChar) || prevChar === "&") {
              continue;
            }
            violations.push(`${path.relative(repoRoot, filePath)}: ${m[0]}`);
          }
        }
      }
      expect(violations).toEqual([]);
    });
  });

  describe("Requirement 12: Focus Trap Detachment Recovery & Inline Focus Handoffs (ADR-2676)", () => {
    it("enforces custom-vue/require-inline-focus-handoff across dropzones, error alerts, and subject-portal retry scripts (ADR-2676)", async () => {
      const uiExports = await import("../index.js");
      expect(uiExports.handoffRetryFocus).toBeTypeOf("function");
      expect(uiExports.useRetryFocusHandoff).toBeTypeOf("function");

      const dropzoneSrc = fs.readFileSync(
        path.join(uiDir, "src/components/clinical/ClinicalDropzone.vue"),
        "utf-8"
      );
      expect(dropzoneSrc).toContain("handoffFocus");
      expect(dropzoneSrc).toContain(".clinical-dropzone-browse-btn");

      const canvasErrorSrc = fs.readFileSync(
        path.join(webSrcDir, "components/canvas/CanvasErrorAlert.vue"),
        "utf-8"
      );
      expect(canvasErrorSrc).toContain("handoffRetryFocus");

      const portalFeaturesDir = path.join(
        repoRoot,
        "apps/subject-portal/src/features"
      );
      for (const scriptName of ["tasks.js", "inbox.js", "compliance.js"]) {
        const scriptSrc = fs.readFileSync(
          path.join(portalFeaturesDir, scriptName),
          "utf-8"
        );
        expect(
          /handoffRetryFocus|handoffFocus/.test(scriptSrc),
          `Expected ${scriptName} to coordinate retry focus via handoffRetryFocus or handoffFocus`
        ).toBe(true);
      }

      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const invalidProbes = [
        {
          filePath: path.join(
            uiDir,
            "src/components/clinical/__SyntheticDropzoneInvalid.vue"
          ),
          code: `<template>\n  <div>\n    <button type="button" class="clinical-dropzone-browse-btn">Browse</button>\n    <button v-if="hasFile" type="button" class="clinical-dropzone-remove-btn" @click="emit('remove')">Remove</button>\n  </div>\n</template>\n<script setup>\ndefineProps({ hasFile: Boolean });\nconst emit = defineEmits(["remove"]);\n</script>\n`,
        },
        {
          filePath: path.join(
            webSrcDir,
            "components/canvas/__SyntheticErrorAlertInvalid.vue"
          ),
          code: `<template>\n  <div role="alert">\n    <button type="button" data-testid="canvas-error-retry" @click="$emit('retry')">Retry</button>\n  </div>\n</template>\n<script setup>\ndefineEmits(["retry"]);\n</script>\n`,
        },
        {
          filePath: path.join(
            portalFeaturesDir,
            "__SyntheticPortalRetryInvalid.js"
          ),
          code: `export async function retrySyntheticVisits() {\n  await Promise.resolve();\n}\n`,
        },
      ];

      for (const probe of invalidProbes) {
        const [result] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        const focusErrors = result.messages.filter(
          (m) =>
            m.ruleId === "custom-vue/require-inline-focus-handoff" &&
            m.severity === 2
        );
        expect(
          focusErrors,
          `Expected require-inline-focus-handoff error for ${probe.filePath}`
        ).toHaveLength(1);
      }

      const validProbes = [
        {
          filePath: path.join(
            uiDir,
            "src/components/clinical/ClinicalDropzone.vue"
          ),
          code: dropzoneSrc,
        },
        {
          filePath: path.join(
            webSrcDir,
            "components/canvas/CanvasErrorAlert.vue"
          ),
          code: canvasErrorSrc,
        },
        {
          filePath: path.join(portalFeaturesDir, "compliance.js"),
          code: fs.readFileSync(
            path.join(portalFeaturesDir, "compliance.js"),
            "utf-8"
          ),
        },
      ];

      for (const probe of validProbes) {
        const [result] = await eslint.lintText(probe.code, {
          filePath: probe.filePath,
        });
        expect(
          result.messages.filter(
            (m) => m.ruleId === "custom-vue/require-inline-focus-handoff"
          )
        ).toEqual([]);
      }
    });
  });

  describe("Requirement 13: Unified CSS Cascade, >= 69 Canonical Semantic Text Pairs & Same-Origin Pre-Paint Theme Bootstrap (ADR-2690)", () => {
    const tokensCss = fs.readFileSync(path.join(uiDir, "tokens.css"), "utf-8");
    const lightTheme = parseCssBlockVars(tokensCss, /:root\s*\{/);
    const darkTheme = {
      ...lightTheme,
      ...parseCssBlockVars(tokensCss, /:root\[data-theme="dark"\][^{]*\{/),
    };
    const autoDarkTheme = {
      ...lightTheme,
      ...parseCssBlockVars(
        tokensCss,
        /:root:not\(\[data-theme="light"\]\),\s*:root\[data-theme="auto"\]\s*\{/
      ),
    };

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

    it("eliminates surface-as-text rules and wires pre-paint same-origin theme-bootstrap.js + ClinicalThemeToggle across web, subject-portal, and VitePress", () => {
      const surfaceAsTextPattern =
        /(?<![-\w])color\s*:\s*var\(--semantic-color-surface\)/;

      const aiLabelCss = fs.readFileSync(
        path.join(webSrcDir, "components/ai/AiLabel.vue"),
        "utf-8"
      );
      expect(aiLabelCss).toContain("var(--semantic-color-text-on-ai)");
      expect(aiLabelCss).not.toMatch(surfaceAsTextPattern);

      const digitizationVue = fs.readFileSync(
        path.join(webSrcDir, "views/ProtocolDigitizationView.vue"),
        "utf-8"
      );
      expect(digitizationVue).toContain("var(--semantic-color-text-on-status)");
      expect(digitizationVue).not.toMatch(surfaceAsTextPattern);

      const binderVue = fs.readFileSync(
        path.join(webSrcDir, "components/etmf/TmfBinderTree.vue"),
        "utf-8"
      );
      expect(binderVue).toContain("var(--semantic-color-text-on-primary)");
      expect(binderVue).not.toMatch(surfaceAsTextPattern);

      const portalCss = fs.readFileSync(
        path.join(portalSrcDir, "style.css"),
        "utf-8"
      );
      expect(portalCss).toContain("var(--semantic-color-text-on-solid)");
      expect(portalCss).toContain("var(--semantic-color-text-on-primary)");
      expect(portalCss).not.toMatch(surfaceAsTextPattern);

      for (const htmlPath of [
        path.join(repoRoot, "apps/web/index.html"),
        path.join(repoRoot, "apps/subject-portal/index.html"),
      ]) {
        const html = fs.readFileSync(htmlPath, "utf-8");
        expect(html).toMatch(
          /<head>[\s\S]*<script src="%BASE_URL%theme-bootstrap\.js"><\/script>[\s\S]*<\/head>/
        );
        // Zero inline <script> bodies (strict script-src 'self')
        const inlineScripts = [
          ...html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi),
        ].filter(([, attrs, body]) => !/\bsrc=/.test(attrs) || body.trim());
        expect(inlineScripts).toEqual([]);
      }

      const appShell = fs.readFileSync(
        path.join(webSrcDir, "components/AppShell.vue"),
        "utf-8"
      );
      expect(appShell).toContain("ClinicalThemeToggle");

      const portalHeader = fs.readFileSync(
        path.join(portalSrcDir, "components/PortalHeader.vue"),
        "utf-8"
      );
      expect(portalHeader).toContain("ClinicalThemeToggle");

      const vitepressTheme = fs.readFileSync(
        path.join(repoRoot, "docs/.vitepress/theme/index.js"),
        "utf-8"
      );
      expect(vitepressTheme).toContain("bootstrapTheme");
      expect(vitepressTheme).toContain("subscribeThemeSync");
      expect(vitepressTheme).toContain("readStoredThemePreference");
    });
  });
});

describe("ADR-2679 centralized Lucide icons and zero-emoji guardrails", () => {
  it("eliminates Unicode emojis and makeLucideIcon across runtime UI, locales, fixtures, and VitePress theme", async () => {
    const fsMod = await import("node:fs");
    const pathMod = await import("node:path");
    const repoRoot = pathMod.resolve(import.meta.dirname, "../../..");
    const scopes = [
      "packages/ui",
      "apps/web",
      "apps/subject-portal",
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

    function collect(dir, acc = []) {
      if (!fsMod.existsSync(dir)) return acc;
      for (const ent of fsMod.readdirSync(dir, { withFileTypes: true })) {
        if (skipDirs.has(ent.name)) continue;
        const full = pathMod.join(dir, ent.name);
        if (ent.isDirectory()) collect(full, acc);
        else if (/\.(vue|ts|js|mjs|cjs|css|html|svg|json)$/.test(ent.name))
          acc.push(full);
      }
      return acc;
    }

    const emojiViolations = [];
    const helperViolations = [];
    for (const s of scopes) {
      for (const f of collect(pathMod.join(repoRoot, s))) {
        const rel = pathMod.relative(repoRoot, f).split(pathMod.sep).join("/");
        const text = fsMod.readFileSync(f, "utf8");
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

  it("enforces custom-vue/no-emoji-glyphs and PascalCase no-unlabeled-glyph-button in ESLint", async () => {
    const pathMod = await import("node:path");
    const { ESLint } = await import("eslint");
    const repoRoot = pathMod.resolve(import.meta.dirname, "../../..");
    const eslint = new ESLint({ cwd: repoRoot });

    const rocket = String.fromCodePoint(0x1f680);
    const flagUs = String.fromCodePoint(0x1f1fa, 0x1f1f8);
    const keycapOne = "1\uFE0F\u20E3";

    const [vueRes] = await eslint.lintText(
      `<template><div>${rocket}</div></template>\n`,
      { filePath: pathMod.join(repoRoot, "apps/web/src/views/EmojiProbe.vue") }
    );
    expect(
      vueRes.messages.some((m) => m.ruleId === "custom-vue/no-emoji-glyphs")
    ).toBe(true);

    const [jsonRes] = await eslint.lintText(
      JSON.stringify({ flag: flagUs, step: keycapOne }) + "\n",
      { filePath: pathMod.join(repoRoot, "apps/web/src/locales/en.json") }
    );
    expect(
      jsonRes.messages.some((m) => m.ruleId === "custom-vue/no-emoji-glyphs")
    ).toBe(true);

    const [btnBad] = await eslint.lintText(
      '<template><button type="button"><ClinicalIcon name="x" /></button></template>\n',
      { filePath: pathMod.join(repoRoot, "apps/web/src/views/BtnProbe.vue") }
    );
    expect(
      btnBad.messages.some(
        (m) => m.ruleId === "custom-vue/no-unlabeled-glyph-button"
      )
    ).toBe(true);

    const [btnGood] = await eslint.lintText(
      '<template><button type="button" aria-label="Close dialog"><ClinicalIcon name="x" /></button></template>\n',
      { filePath: pathMod.join(repoRoot, "apps/web/src/views/BtnProbe.vue") }
    );
    expect(
      btnGood.messages.some(
        (m) => m.ruleId === "custom-vue/no-unlabeled-glyph-button"
      )
    ).toBe(false);
  });

  it("renders 1.75px stroke Lucide vectors via ClinicalIcon and renderClinicalIconSvg and throws on unknown names", async () => {
    const fsMod = await import("node:fs");
    const pathMod = await import("node:path");
    const { createSSRApp, h } = await import("vue");
    const { renderToString } = await import("vue/server-renderer");
    const uiExports = await import("../index.js");

    expect(uiExports.CLINICAL_ICON_STROKE_WIDTH).toBe(1.75);
    expect(uiExports.CLINICAL_ICON_NAMES.length).toBe(
      uiExports.CLINICAL_SHELL_ICON_NAMES.length +
        uiExports.CLINICAL_ROUTE_ICON_NAMES.length
    );

    const rootDts = fsMod.readFileSync(
      pathMod.join(import.meta.dirname, "../index.d.ts"),
      "utf8"
    );
    const iconsDts = fsMod.readFileSync(
      pathMod.join(import.meta.dirname, "../icons.d.ts"),
      "utf8"
    );
    const dts = `${rootDts}\n${iconsDts}`;
    for (const iconName of uiExports.CLINICAL_ICON_NAMES) {
      expect(dts).toContain(`"${iconName}"`);
    }

    for (const [iconName, size] of [
      ["info", 16],
      ["shield-check", 20],
    ]) {
      const ssrHtml = await renderToString(
        createSSRApp({
          render: () => h(uiExports.ClinicalIcon, { name: iconName, size }),
        })
      );
      expect(ssrHtml).toContain('stroke-width="1.75"');
      expect(ssrHtml).toContain('aria-hidden="true"');
      expect(ssrHtml).toContain('focusable="false"');
      expect(ssrHtml).toContain(`width="${size}"`);
      expect(ssrHtml).toContain(`height="${size}"`);

      const helperSvg = uiExports.renderClinicalIconSvg(iconName, { size });
      expect(helperSvg).toContain('stroke-width="1.75"');
      expect(helperSvg).toContain('aria-hidden="true"');
      expect(helperSvg).toContain('focusable="false"');
      expect(helperSvg).toContain(`width="${size}"`);
      expect(helperSvg).toContain(`height="${size}"`);
    }

    expect(() => uiExports.resolveClinicalIcon("not-a-valid-icon")).toThrow(
      /Unknown ClinicalIcon name/
    );
    expect(() =>
      uiExports.renderClinicalIconSvg("not-a-valid-icon", { size: 16 })
    ).toThrow(/Unknown ClinicalIcon name/);
  });
});

describe("Slot-projected ClinicalRecordCard, shared use2DGrid & scroll-wrapper / sort-glyph guardrails", () => {
  it("requires position: relative (or sticky/absolute/fixed) on every scroll wrapper across packages/ui, apps/web/src, and apps/subject-portal/src", async () => {
    const { walkCssRuleBlocks } =
      await import("../../../scripts/eslint/shared.mjs");
    const overflowRe = /\boverflow(?:-x)?\s*:\s*(?:auto|scroll)\b/i;
    const posRe = /\bposition\s*:\s*(?:relative|sticky|absolute|fixed)\b/i;

    const files = [
      path.join(uiDir, "tokens.css"),
      path.join(uiDir, "responsive.css"),
      ...walkFiles(path.join(uiDir, "src"), [".vue", ".css"]),
      ...walkFiles(webSrcDir, [".vue", ".css"]),
      ...walkFiles(portalSrcDir, [".vue", ".css"]),
    ];

    const violations = [];
    for (const file of files) {
      const rel = path.relative(repoRoot, file).split(path.sep).join("/");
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

    const responsiveCss = fs.readFileSync(
      path.join(uiDir, "responsive.css"),
      "utf-8"
    );
    expect(responsiveCss).toMatch(
      /@media\s*\(min-width:\s*481px\)\s*\{[\s\S]*?\.scrollable-table-wrapper\s+table\s*\{[\s\S]*?min-width:\s*600px/
    );
    expect(responsiveCss).toContain(".scrollable-table-wrapper--matrix table");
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
    expect(tableSfc).toMatch(/\.pagination-btn\s*\{[\s\S]*?min-height:\s*44px/);
    expect(tableSfc).toContain("48px");
  });

  it("wires shared use2DGrid roving tabindex across all eight EXEMPT_2D_CLINICAL_MATRICES", async () => {
    const { EXEMPT_2D_CLINICAL_MATRICES } =
      await import("../../../scripts/eslint/allowlists/index.mjs");
    expect(EXEMPT_2D_CLINICAL_MATRICES).toHaveLength(8);
    for (const relMatrix of EXEMPT_2D_CLINICAL_MATRICES) {
      const fullPath = path.join(webSrcDir, relMatrix);
      const src = fs.readFileSync(fullPath, "utf-8");
      const usesDirectOrComposable =
        src.includes("use2DGrid") ||
        (relMatrix.endsWith("DocumentGrid.vue") &&
          fs
            .readFileSync(
              path.join(
                webSrcDir,
                "components/etmf/document-grid/useDocumentGridState.js"
              ),
              "utf-8"
            )
            .includes("use2DGrid"));
      expect(
        usesDirectOrComposable,
        `${relMatrix} must wire shared use2DGrid`
      ).toBe(true);
      expect(
        /getCellTabindex|getActiveCellTabindex|gridCellBind/.test(src),
        `${relMatrix} must bind roving tabindex`
      ).toBe(true);
    }
  });

  it("fails ESLint when a scroll wrapper omits position: relative or when ClinicalDataTable contains Unicode sort characters", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const [badCssScroll] = await eslint.lintText(
      `.table-wrap {\n  overflow-x: auto;\n}\n`,
      { filePath: path.join(webSrcDir, "components/__BadScroll.css") }
    );
    expect(
      badCssScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toHaveLength(1);

    const [badVueInlineScroll] = await eslint.lintText(
      `<template>\n  <div style="overflow-x: auto">content</div>\n</template>\n`,
      { filePath: path.join(webSrcDir, "views/__BadInlineScroll.vue") }
    );
    expect(
      badVueInlineScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toHaveLength(1);

    const [goodCssScroll] = await eslint.lintText(
      `.table-wrap {\n  position: relative;\n  overflow-x: auto;\n}\n`,
      { filePath: path.join(webSrcDir, "components/__GoodScroll.css") }
    );
    expect(
      goodCssScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toEqual([]);

    const [badUnicodeSort] = await eslint.lintText(
      `<template>\n  <button type="button" class="sort-button">Name <span>⇅</span></button>\n</template>\n`,
      {
        filePath: path.join(
          uiDir,
          "src/components/clinical/__ClinicalDataTableSortProbe.vue"
        ),
      }
    );
    expect(
      badUnicodeSort.messages.filter(
        (m) => m.ruleId === "custom-vue/no-unicode-sort-glyphs"
      )
    ).toHaveLength(1);
  });

  describe("Dynamic Viewport Tiers, Safe-Area Insets, Docked Drawers & Zero Raw Overlays Across Web + Subject Portal (ADR-FRONTEND-20261130)", () => {
    it("enforces viewport-fit=cover without inline scripts in both apps/web/index.html and apps/subject-portal/index.html", () => {
      for (const relHtml of [
        "apps/web/index.html",
        "apps/subject-portal/index.html",
      ]) {
        const html = fs.readFileSync(path.join(repoRoot, relHtml), "utf-8");
        expect(html, `${relHtml} must declare viewport-fit=cover`).toMatch(
          /<meta\s+[^>]*name=["']viewport["'][^>]*content=["'][^"']*viewport-fit=cover[^"']*["']/i
        );
        expect(html, `${relHtml} must preserve theme-bootstrap.js`).toContain(
          "theme-bootstrap.js"
        );
        const inlineScripts = [
          ...html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi),
        ].filter(([, attrs, body]) => !/\bsrc\s*=/.test(attrs) && body.trim());
        expect(
          inlineScripts,
          `${relHtml} must contain zero inline scripts`
        ).toEqual([]);
      }
    });

    it("defines safe-area inset tokens and dvh overlay tokens with vh fallbacks in tokens.css and responsive.css", () => {
      const tokensCssContent = fs.readFileSync(
        path.join(uiDir, "tokens.css"),
        "utf-8"
      );
      const responsiveCss = fs.readFileSync(
        path.join(uiDir, "responsive.css"),
        "utf-8"
      );
      for (const token of [
        "--safe-area-inset-top",
        "--safe-area-inset-right",
        "--safe-area-inset-bottom",
        "--safe-area-inset-left",
      ]) {
        expect(tokensCssContent).toContain(token);
      }
      expect(responsiveCss).toContain("--overlay-height-full: 100vh;");
      expect(responsiveCss).toContain("--overlay-height-full: 100dvh;");
      expect(responsiveCss).toContain("--overlay-max-height: 90vh;");
      expect(responsiveCss).toContain("--overlay-max-height: 90dvh;");
      expect(responsiveCss).toContain("--overlay-sheet-max-height: 90vh;");
      expect(responsiveCss).toContain("--overlay-sheet-max-height: 90dvh;");
    });

    it("eliminates all raw modal/drawer overlay markup, native dialog roles, and legacy raw-overlay allowlists across both apps/web and apps/subject-portal", async () => {
      const { LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST } =
        await import("../../../scripts/eslint/allowlists/index.mjs");
      expect([...LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST]).toEqual([]);

      const noRawOverlaysRuleSrc = fs.readFileSync(
        path.join(repoRoot, "scripts/eslint/rules/no-raw-overlays.mjs"),
        "utf-8"
      );
      expect(noRawOverlaysRuleSrc).not.toContain("importsFocusTrap");

      const drawerGuardSrc = fs.readFileSync(
        path.join(repoRoot, "scripts/eslint-drawer-overlay-guard.mjs"),
        "utf-8"
      );
      expect(drawerGuardSrc).not.toContain("SyncDrawer.vue");

      const allAppVueFiles = [
        ...walkFiles(webSrcDir, [".vue"]),
        ...walkFiles(portalSrcDir, [".vue"]),
      ];
      const rawOverlayTagRe =
        /<(?:div|section|aside)\b[^>]*class=["'][^"']*(?:(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)|overlay-backdrop)/i;
      const rawDialogRoleRe =
        /<(?:div|section|aside)\b[^>]*\brole=["'](?:alert)?dialog["']/i;

      const offenders = [];
      for (const file of allAppVueFiles) {
        const src = fs.readFileSync(file, "utf-8");
        const tmpl = src.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1];
        if (!tmpl) continue;
        if (rawOverlayTagRe.test(tmpl) || rawDialogRoleRe.test(tmpl)) {
          offenders.push(path.relative(repoRoot, file));
        }
      }
      expect(offenders).toEqual([]);

      const { ESLint } = await import("eslint");
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      for (const probePath of [
        path.join(portalSrcDir, "components/__SyntheticPortalRawModal.vue"),
        path.join(portalSrcDir, "components/SyncDrawer.vue"),
        path.join(webSrcDir, "components/__SyntheticWebRawDialog.vue"),
      ]) {
        const [res] = await eslint.lintText(
          `<template>
  <div v-if="open" class="modal-overlay" role="presentation" @click.self="open = false">
    <div ref="el" role="dialog" aria-modal="true" aria-label="Synthetic">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui";
const open = ref(true);
const el = ref(null);
useFocusTrap(el, { isOpen: open });
</script>
`,
          { filePath: probePath }
        );
        expect(
          res.messages.some((m) => m.ruleId === "custom-vue/no-raw-overlays"),
          `Expected custom-vue/no-raw-overlays rejection on ${path.relative(repoRoot, probePath)}`
        ).toBe(true);
      }
    });
  });
});

describe("Heading hierarchy and fragment anchor ESLint gates", () => {
  it("flags unguarded <a href='#...'> links and skipped heading increments in Vue templates", async () => {
    const vueParser = await import("vue-eslint-parser");
    const { Linter } = await import("eslint");
    const { consistentHeadingHierarchy, noUnguardedFragmentLinks } =
      await import("../../../scripts/eslint/rules/heading-and-anchor-gates.mjs");

    const linter = new Linter({ configType: "flat" });
    const config = [
      {
        files: ["**/*.vue"],
        languageOptions: { parser: vueParser.default || vueParser },
        plugins: {
          gate: {
            rules: {
              "no-unguarded-fragment-links": noUnguardedFragmentLinks,
              "consistent-heading-hierarchy": consistentHeadingHierarchy,
            },
          },
        },
        rules: {
          "gate/no-unguarded-fragment-links": "error",
          "gate/consistent-heading-hierarchy": "error",
        },
      },
    ];

    const invalidMessages = linter.verify(
      '<template><a class="skip-link" href="#main-content">Skip</a><main id="main-content"><h1>View Title</h1><h3>Skipped H2</h3></main></template>',
      config,
      { filename: "apps/web/src/views/BadView.vue" }
    );
    expect(invalidMessages.map((m) => m.ruleId)).toEqual([
      "gate/no-unguarded-fragment-links",
      "gate/consistent-heading-hierarchy",
    ]);

    const validMessages = linter.verify(
      '<template><ClinicalAnchorLink class="skip-link" target-id="main-content">Skip</ClinicalAnchorLink><main id="main-content"><h1>View Title</h1><h2>Section</h2><h3>Subsection</h3><h2>Modal</h2></main></template>',
      config,
      { filename: "apps/web/src/views/GoodView.vue" }
    );
    expect(validMessages).toEqual([]);

    const optionalIntermediateIfMessages = linter.verify(
      '<template><main><h1>View Title</h1><section v-if="showBanner"><h2>Optional Banner</h2></section><h3>Skipped When Banner Absent</h3></main></template>',
      config,
      { filename: "apps/web/src/views/OptionalIntermediateIfView.vue" }
    );
    expect(optionalIntermediateIfMessages).toHaveLength(1);
    expect(optionalIntermediateIfMessages[0].ruleId).toBe(
      "gate/consistent-heading-hierarchy"
    );
    expect(optionalIntermediateIfMessages[0].message).toContain(
      "Skipped heading level from <h1> to <h3> when a conditional branch is absent"
    );

    const partialElseMessages = linter.verify(
      '<template><main><h1>View Title</h1><section v-if="hasIntro"><h2>Intro</h2></section><section v-else><p>No intro</p></section><h3>Details</h3></main></template>',
      config,
      { filename: "apps/web/src/views/PartialElseView.vue" }
    );
    expect(partialElseMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const mutuallyExclusiveTabMessages = linter.verify(
      "<template><div><h2>Pipeline</h2><div v-if=\"tab === 'domains'\"><h3>Domains</h3></div><div v-if=\"tab === 'define_xml'\"><h4>VLM Summary</h4></div></div></template>",
      config,
      { filename: "apps/web/src/components/TabSkipConsole.vue" }
    );
    expect(mutuallyExclusiveTabMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const vShowOptionalMessages = linter.verify(
      '<template><main><h1>View Title</h1><h2 v-show="isExpanded">Collapsible Section</h2><h3>Subsection</h3></main></template>',
      config,
      { filename: "apps/web/src/views/VShowSkipView.vue" }
    );
    expect(vShowOptionalMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const optionalRootHeadingMessages = linter.verify(
      '<template><section><h2 v-if="title">{{ title }}</h2><h3>Subsection</h3></section></template>',
      config,
      { filename: "apps/web/src/components/OptionalRootSection.vue" }
    );
    expect(optionalRootHeadingMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const exhaustiveElseValidMessages = linter.verify(
      '<template><main><h1>View Title</h1><h2 v-if="isAdmin">Admin Section</h2><h2 v-else-if="isMonitor">Monitor Section</h2><h2 v-else>Standard Section</h2><h3>Details</h3></main></template>',
      config,
      { filename: "apps/web/src/views/ExhaustiveBranchesView.vue" }
    );
    expect(exhaustiveElseValidMessages).toEqual([]);
  });
});
