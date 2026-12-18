import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
  collectDefinedCssVars,
  contrastRatio,
  extractVarUsagesWithoutFallback,
  loadUiDesignTokens,
  parseCssBlockVars,
  parseRuleProps,
  resolveCssColorExpr,
  walkFiles,
} from "ui/vitest";
import { walkCssRuleBlocks } from "../../../../scripts/eslint/shared.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, "../..");
const webSrcDir = path.join(appRoot, "src");

const REQUIRED_SHARED_ALIASES = [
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
] as const;

describe("apps/web Design System Harmony — CSS Tokens, Contrast & Cascade", () => {
  const { lightTheme, darkTheme, uiDefinedVars } = loadUiDesignTokens();
  const webStyleCss = fs.readFileSync(
    path.join(webSrcDir, "style.css"),
    "utf-8"
  );

  it("consumes shared packages/ui tokens and utilities without duplicating :root aliases, resets, or global primitives", () => {
    const webAliases = parseCssBlockVars(webStyleCss, /:root\s*\{/);

    for (const alias of REQUIRED_SHARED_ALIASES) {
      expect(
        webAliases[alias],
        `apps/web/src/style.css must not duplicate ${alias}`
      ).toBeUndefined();
    }

    expect(
      webStyleCss,
      "apps/web/src/style.css must import tokens.css"
    ).toContain('@import "../../../packages/ui/tokens.css";');
    expect(
      webStyleCss,
      "apps/web/src/style.css must import responsive.css"
    ).toContain('@import "../../../packages/ui/responsive.css";');
    expect(
      webStyleCss,
      "apps/web/src/style.css must not duplicate * reset"
    ).not.toMatch(/(?:^|\n)\*\s*\{/);
    expect(
      webStyleCss,
      "apps/web/src/style.css must not duplicate .form-actions"
    ).not.toMatch(/\.form-actions\s*\{/);
    expect(
      webStyleCss,
      "apps/web/src/style.css must not duplicate .btn-primary"
    ).not.toMatch(/(?:^|\n)\.btn-primary\s*\{/);
    expect(
      webStyleCss,
      "apps/web/src/style.css must not redeclare .touch-target"
    ).not.toMatch(/\.(?:min-)?touch-target(?:-interactive)?\b/);
  });

  it("reserves --semantic-color-ai* exclusively for governed components/ai/ files", () => {
    const statusBlocks =
      webStyleCss.match(
        /\.(status-[a-z-]+|validation-[a-z-]+|sync-badge|has-error|lookup-[a-z-]+)[^{]*\{[^}]*\}/g
      ) || [];
    for (const block of statusBlocks) {
      expect(block).not.toContain("--semantic-color-ai");
    }

    const sourceFiles = walkFiles(webSrcDir, [".vue", ".css", ".js", ".ts"]);
    const unauthorizedAiTokenFiles: string[] = [];
    for (const file of sourceFiles) {
      const rel = path.relative(webSrcDir, file).split(path.sep).join("/");
      if (rel.startsWith("components/ai/")) continue;
      const text = fs
        .readFileSync(file, "utf-8")
        .replace(/\/\*[\s\S]*?\*\//g, "");
      if (/--(?:semantic-)?color-ai(?:-[a-zA-Z0-9_-]+)?\b/.test(text)) {
        unauthorizedAiTokenFiles.push(rel);
      }
    }
    expect(unauthorizedAiTokenFiles).toEqual([]);
  });

  it("reports zero unresolved CSS variable references without fallbacks across apps/web/src", () => {
    const webDefined = new Set([
      ...uiDefinedVars,
      ...collectDefinedCssVars(webStyleCss),
    ]);
    const webFiles = walkFiles(webSrcDir, [".js", ".ts", ".vue", ".css"]);

    const unresolved: string[] = [];
    for (const file of webFiles) {
      const content = fs.readFileSync(file, "utf-8");
      const localDefs = collectDefinedCssVars(content);
      for (const varName of extractVarUsagesWithoutFallback(content)) {
        if (!webDefined.has(varName) && !localDefs.has(varName)) {
          unresolved.push(`${path.relative(appRoot, file)} -> ${varName}`);
        }
      }
    }
    expect(unresolved).toEqual([]);
  });

  it("achieves >= 4.5:1 WCAG AA contrast on clinician CRF designer badges and buttons in light and dark themes", () => {
    const webMapLight = {
      ...lightTheme,
      ...parseCssBlockVars(webStyleCss, /:root\s*\{/),
    };
    const webMapDark = {
      ...darkTheme,
      ...parseCssBlockVars(webStyleCss, /:root\s*\{/),
    };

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
      ] as const) {
        const fg = resolveCssColorExpr(props!.color, map);
        const bg = resolveCssColorExpr(
          props!["background-color"] ||
            props!.background ||
            "var(--semantic-color-surface)",
          map
        );
        expect(fg, `${name} (${mode}) foreground must resolve`).toBeTruthy();
        expect(bg, `${name} (${mode}) background must resolve`).toBeTruthy();
        const ratio = contrastRatio(fg!, bg!);
        expect(
          ratio,
          `${name} (${mode}): ${fg} on ${bg} = ${ratio.toFixed(2)}:1`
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

    expect(cleanWebCss).toMatch(/\.skip-link\.skip-link:focus-visible/);
  });

  it("requires position: relative (or sticky/absolute/fixed) on every scroll wrapper across apps/web/src", () => {
    const overflowRe = /\boverflow(?:-x)?\s*:\s*(?:auto|scroll)\b/i;
    const posRe = /\bposition\s*:\s*(?:relative|sticky|absolute|fixed)\b/i;

    const files = walkFiles(webSrcDir, [".vue", ".css"]);
    const violations: string[] = [];

    for (const file of files) {
      const rel = path.relative(appRoot, file).split(path.sep).join("/");
      const raw = fs.readFileSync(file, "utf-8");
      const cssBlocks = file.endsWith(".css")
        ? [raw]
        : [...raw.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi)].map(
            (m) => m[1]
          );
      for (const css of cssBlocks) {
        walkCssRuleBlocks(
          css,
          ({
            rawSelectorText,
            body,
          }: {
            rawSelectorText: string;
            body: string;
          }) => {
            if (overflowRe.test(body) && !posRe.test(body)) {
              violations.push(`${rel} (${rawSelectorText.trim()})`);
            }
          }
        );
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
  });
});
