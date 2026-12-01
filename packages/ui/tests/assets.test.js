import { describe, it, expect } from "vitest";
import { ESLint } from "eslint";
import fs from "fs";
import path from "path";

function parseRootTokens(cssContent) {
  const rootMatch = cssContent.match(/:root\s*\{([\s\S]*?)\}/);
  if (!rootMatch) {
    throw new Error("Could not locate :root block in tokens.css");
  }
  const rawTokens = new Map();
  const cleanRoot = rootMatch[1].replace(/\/\*[\s\S]*?\*\//g, "");
  for (const match of cleanRoot.matchAll(
    /(--[a-zA-Z0-9_-]+)\s*:\s*([^;]+);/g
  )) {
    rawTokens.set(match[1], match[2].trim());
  }

  function resolveValue(tokenName, seen = new Set()) {
    if (seen.has(tokenName)) {
      throw new Error(`Circular token reference: ${tokenName}`);
    }
    const raw = rawTokens.get(tokenName);
    if (!raw) {
      throw new Error(`Undefined token in tokens.css: ${tokenName}`);
    }
    const varMatch = raw.match(/^var\(\s*(--[a-zA-Z0-9_-]+)\s*\)$/);
    if (varMatch) {
      const nextSeen = new Set(seen);
      nextSeen.add(tokenName);
      return resolveValue(varMatch[1], nextSeen);
    }
    return raw;
  }

  const resolved = new Map();
  for (const key of rawTokens.keys()) {
    resolved.set(key, resolveValue(key));
  }
  return resolved;
}

function parseThemeOverlayTokens(cssContent, blockRegex, baseTokens) {
  const match = cssContent.match(blockRegex);
  if (!match) {
    throw new Error(`Could not locate theme block matching ${blockRegex}`);
  }
  const rawOverlay = new Map();
  const cleanBlock = match[1].replace(/\/\*[\s\S]*?\*\//g, "");
  for (const m of cleanBlock.matchAll(/(--[a-zA-Z0-9_-]+)\s*:\s*([^;]+);/g)) {
    rawOverlay.set(m[1], m[2].trim());
  }

  function resolveOverlayValue(tokenName, seen = new Set()) {
    if (seen.has(tokenName)) {
      throw new Error(`Circular token reference: ${tokenName}`);
    }
    const raw = rawOverlay.has(tokenName)
      ? rawOverlay.get(tokenName)
      : baseTokens.get(tokenName);
    if (!raw) {
      throw new Error(`Undefined token in theme overlay: ${tokenName}`);
    }
    const varMatch = raw.match(/^var\(\s*(--[a-zA-Z0-9_-]+)\s*\)$/);
    if (varMatch) {
      const nextSeen = new Set(seen);
      nextSeen.add(tokenName);
      return resolveOverlayValue(varMatch[1], nextSeen);
    }
    return raw;
  }

  const merged = new Map(baseTokens);
  for (const key of new Set([...baseTokens.keys(), ...rawOverlay.keys()])) {
    merged.set(key, resolveOverlayValue(key));
  }
  return merged;
}

function hexToRgb(hex) {
  const normalized = hex.trim().replace(/^#/, "");
  const expanded =
    normalized.length === 3
      ? normalized
          .split("")
          .map((c) => c + c)
          .join("")
      : normalized;
  if (!/^[0-9a-fA-F]{6}$/.test(expanded)) {
    throw new Error(`Invalid 6-digit hex color: ${hex}`);
  }
  return [
    parseInt(expanded.slice(0, 2), 16),
    parseInt(expanded.slice(2, 4), 16),
    parseInt(expanded.slice(4, 6), 16),
  ];
}

function relativeLuminance(hex) {
  const [r, g, b] = hexToRgb(hex).map((channel) => {
    const srgb = channel / 255;
    return srgb <= 0.04045 ? srgb / 12.92 : ((srgb + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrastRatio(hexA, hexB) {
  const lumA = relativeLuminance(hexA);
  const lumB = relativeLuminance(hexB);
  const lighter = Math.max(lumA, lumB);
  const darker = Math.min(lumA, lumB);
  return (lighter + 0.05) / (darker + 0.05);
}

describe("CSS Assets and Package Exports", () => {
  const uiDir = path.resolve(__dirname, "..");
  const repoRoot = path.resolve(uiDir, "../..");

  it("should have correct exports in package.json", () => {
    const pkgPath = path.join(uiDir, "package.json");
    const pkg = JSON.parse(fs.readFileSync(pkgPath, "utf-8"));

    expect(pkg.exports).toBeDefined();
    expect(pkg.exports["."]).toBe("./index.js");
    expect(pkg.exports["./theme"]).toEqual({
      types: "./theme.d.ts",
      default: "./src/utils/themeController.js",
    });
    expect(pkg.exports["./tokens.css"]).toBe("./tokens.css");
    expect(pkg.exports["./responsive.css"]).toBe("./responsive.css");
    expect(pkg.exports["./package.json"]).toBe("./package.json");
  });

  it("should have tokens.css with correct root custom properties", () => {
    const tokensPath = path.join(uiDir, "tokens.css");
    expect(fs.existsSync(tokensPath)).toBe(true);

    const content = fs.readFileSync(tokensPath, "utf-8");
    expect(content).toContain(":root");
    expect(content).toContain("--color-primary");
    expect(content).toContain("--color-accent");
    expect(content).toContain("--color-success");
    expect(content).toContain("--color-warning");
    expect(content).toContain("--color-error");
    expect(content).toContain("--color-surface");
    expect(content).toContain("--color-text");
    expect(content).toContain("--color-border-control");
    expect(content).toContain("--semantic-color-border-control");
    expect(content).toContain("--spacing-md");
    expect(content).toContain("--font-size-base");
    expect(content).toContain("--breakpoint-tablet");
    expect(content).toContain("--touch-target-min");
    expect(content).toContain("--control-target-min");
    expect(content).toContain("--semantic-touch-target-min");
    expect(content).toContain("--semantic-control-target-min");
    expect(content).toContain("--drawer-width-sm");
    expect(content).toContain("--drawer-width-md");
    expect(content).toContain("--drawer-width-lg");
    expect(content).toContain("--drawer-width-xl");
    expect(content).toContain("--semantic-drawer-width-sm");
    expect(content).toContain("--semantic-drawer-width-md");
    expect(content).toContain("--semantic-drawer-width-lg");
    expect(content).toContain("--semantic-drawer-width-xl");
  });

  it("should have responsive.css with all required utility classes", () => {
    const responsivePath = path.join(uiDir, "responsive.css");
    expect(fs.existsSync(responsivePath)).toBe(true);

    const content = fs.readFileSync(responsivePath, "utf-8");
    expect(content).toContain(".responsive-grid");
    expect(content).toContain(".grid-layout-responsive");
    expect(content).toContain(".grid-2-responsive");
    expect(content).toContain(".container");
    expect(content).toContain(".touch-target");
    expect(content).toContain(".scrollable-table-wrapper");
    expect(content).toContain("@media (max-width: 640px)");
    expect(content).toContain(".drawer-mobile-full");
    expect(content).toContain(".drawer-panel-mobile-full");
  });

  describe("WCAG 2.2 Relative Luminance Contrast Gates", () => {
    const tokensPath = path.join(uiDir, "tokens.css");
    const tokens = parseRootTokens(fs.readFileSync(tokensPath, "utf-8"));
    const lightSurfaces = ["#ffffff", "#f8fafc", "#f1f5f9", "#eff6ff"];

    it("delivers >= 4.5:1 contrast for all semantic text and interactive foreground tokens across #ffffff, #f8fafc, #f1f5f9, and #eff6ff (SC 1.4.3 / G18)", () => {
      const normalTextTokens = [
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
        "--semantic-color-success-interactive",
        "--semantic-color-success-accent",
        "--semantic-color-warning",
        "--semantic-color-warning-text",
        "--semantic-color-warning-text-dark",
        "--semantic-color-warning-dark",
        "--semantic-color-warning-action",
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

      for (const tokenName of normalTextTokens) {
        const fgHex = tokens.get(tokenName);
        expect(fgHex, `${tokenName} must be defined`).toBeDefined();
        for (const bgHex of lightSurfaces) {
          const ratio = contrastRatio(fgHex, bgHex);
          expect(
            ratio,
            `${tokenName} (${fgHex}) on ${bgHex} achieved ${ratio.toFixed(2)}:1 (< 4.5:1)`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }
    });

    it("delivers >= 4.5:1 normal-text contrast and >= 3:1 large-scale figure contrast (G145) for filled buttons, badges, and wallet gradient cards", () => {
      const surfaceHex = tokens.get("--semantic-color-surface");
      const filledActionAndWalletTokens = [
        "--semantic-color-primary",
        "--semantic-color-primary-dark",
        "--semantic-color-accent",
        "--semantic-color-interactive-primary",
        "--semantic-color-interactive-primary-hover",
        "--semantic-color-warning-action",
        "--semantic-color-success",
        "--semantic-color-success-dark",
        "--semantic-color-error",
        "--semantic-color-ai",
        "--semantic-color-wallet-start",
        "--semantic-color-wallet-end",
      ];

      for (const bgToken of filledActionAndWalletTokens) {
        const bgHex = tokens.get(bgToken);
        const ratio = contrastRatio(surfaceHex, bgHex);
        expect(
          ratio,
          `White text (${surfaceHex}) on ${bgToken} (${bgHex}) achieved ${ratio.toFixed(2)}:1 (< 4.5:1)`
        ).toBeGreaterThanOrEqual(4.5);
      }

      // Large-scale heading and wallet gradient tokens against light surfaces (G145 >= 3:1)
      for (const largeToken of [
        "--semantic-color-wallet-start",
        "--semantic-color-wallet-end",
        "--semantic-color-primary",
        "--semantic-color-primary-dark",
      ]) {
        const fgHex = tokens.get(largeToken);
        for (const bgHex of lightSurfaces) {
          expect(contrastRatio(fgHex, bgHex)).toBeGreaterThanOrEqual(3);
        }
      }
    });

    it("delivers >= 4.5:1 contrast for semantic status badge foreground/background pairs and inverse chrome tokens", () => {
      const badgePairs = [
        ["--semantic-color-success", "--semantic-color-success-bg"],
        ["--semantic-color-success-dark", "--semantic-color-success-bg"],
        ["--semantic-color-success", "--semantic-color-success-bg-soft"],
        ["--semantic-color-warning", "--semantic-color-warning-bg"],
        ["--semantic-color-warning-dark", "--semantic-color-warning-bg-badge"],
        ["--semantic-color-warning", "--semantic-color-warning-bg-soft"],
        ["--semantic-color-warning", "--semantic-color-warning-bg-light"],
        ["--semantic-color-error", "--semantic-color-error-bg"],
        ["--semantic-color-error-text-dark", "--semantic-color-error-bg"],
        ["--semantic-color-error", "--semantic-color-error-bg-soft"],
        ["--semantic-color-error", "--semantic-color-error-bg-row"],
        ["--semantic-color-info", "--semantic-color-info-bg"],
        ["--semantic-color-info", "--semantic-color-info-bg-soft"],
        ["--semantic-color-info", "--semantic-color-info-light"],
        ["--semantic-color-primary", "--semantic-color-primary-light"],
        ["--semantic-color-primary-dark", "--semantic-color-primary-light"],
        ["--semantic-color-ai", "--semantic-color-ai-bg"],
        ["--semantic-color-ai-dark", "--semantic-color-ai-bg"],
        ["--semantic-color-text-inverse", "--semantic-color-surface-inverse"],
        [
          "--semantic-color-text-inverse-muted",
          "--semantic-color-surface-inverse",
        ],
        [
          "--semantic-color-text-inverse-muted",
          "--semantic-color-surface-elevated",
        ],
        ["--semantic-color-accent-inverse", "--semantic-color-surface-inverse"],
        [
          "--semantic-color-emerald-inverse-text",
          "--semantic-color-surface-inverse",
        ],
      ];

      for (const [fgToken, bgToken] of badgePairs) {
        const fgHex = tokens.get(fgToken);
        const bgHex = tokens.get(bgToken);
        const ratio = contrastRatio(fgHex, bgHex);
        expect(
          ratio,
          `${fgToken} (${fgHex}) on ${bgToken} (${bgHex}) achieved ${ratio.toFixed(2)}:1 (< 4.5:1)`
        ).toBeGreaterThanOrEqual(4.5);
      }
    });

    it("delivers >= 3:1 non-text boundary contrast for --semantic-color-border-control across light surfaces while preserving subtle --semantic-color-border (SC 1.4.11)", () => {
      const controlBorderHex = tokens.get("--semantic-color-border-control");
      const passiveBorderHex = tokens.get("--semantic-color-border");

      expect(controlBorderHex).toBe(tokens.get("--color-border-control"));
      expect(passiveBorderHex).toBe("#e2e8f0");

      for (const bgHex of lightSurfaces) {
        const ratio = contrastRatio(controlBorderHex, bgHex);
        expect(
          ratio,
          `--semantic-color-border-control (${controlBorderHex}) on ${bgHex} achieved ${ratio.toFixed(2)}:1 (< 3:1)`
        ).toBeGreaterThanOrEqual(3);
      }
    });

    it("standardizes 24px --control-target-min while preserving 48px --touch-target-min (SC 2.5.8 / SC 2.5.5)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      expect(tokens.get("--control-target-min")).toBe("24px");
      expect(tokens.get("--semantic-control-target-min")).toBe("24px");
      expect(tokens.get("--touch-target-min")).toBe("48px");
      expect(tokens.get("--semantic-touch-target-min")).toBe("48px");
      expect(tokensContent).toContain("@media (forced-colors: active)");
      expect(tokensContent).toContain("outline: 2px solid Highlight");
    });

    it("delivers >= 3:1 (specifically >= 6.34:1) dual focus-visible ring contrast across #ffffff, #f8fafc, #026597, #1e293b, #0f172a, and #090d16 (SC 2.4.7 / SC 1.4.11 / C40)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      const darkTokens = parseThemeOverlayTokens(
        tokensContent,
        /:root\[data-theme="dark"\][\s\S]*?\{([\s\S]*?)\}/,
        tokens
      );

      const requiredSurfaces = [
        "#ffffff",
        "#f8fafc",
        "#026597",
        "#1e293b",
        "#0f172a",
        "#090d16",
      ];

      const innerHaloHex = tokens.get("--semantic-color-text-on-solid");
      const lightOuterOutlineHex = tokens.get("--semantic-color-accent");
      expect(innerHaloHex).toBe("#ffffff");
      expect(lightOuterOutlineHex).toBe("#4338ca");

      // Adjacent contrast between inner halo (#ffffff) and outer outline (#4338ca) exceeds 3:1 (8.69:1)
      expect(
        contrastRatio(innerHaloHex, lightOuterOutlineHex)
      ).toBeGreaterThanOrEqual(3);

      // Across all six light, brand, and dark surfaces, at least one ring of the two-color indicator achieves >= 6.34:1 (>= 3:1 SC 1.4.11)
      for (const surfaceHex of requiredSurfaces) {
        const innerContrast = contrastRatio(innerHaloHex, surfaceHex);
        const outerContrast = contrastRatio(lightOuterOutlineHex, surfaceHex);
        const dualRingContrast = Math.max(innerContrast, outerContrast);
        expect(
          dualRingContrast,
          `Light-theme dual focus ring (${innerHaloHex} + ${lightOuterOutlineHex}) on ${surfaceHex} achieved ${dualRingContrast.toFixed(2)}:1 (< 3:1)`
        ).toBeGreaterThanOrEqual(6.34);
      }

      // Dark-theme token overlay: --semantic-color-text-on-solid (#ffffff) + --semantic-color-accent (#a5b4fc)
      const darkInnerHaloHex = darkTokens.get("--semantic-color-text-on-solid");
      const darkOuterOutlineHex = darkTokens.get("--semantic-color-accent");
      expect(darkInnerHaloHex).toBe("#ffffff");
      expect(darkOuterOutlineHex).toBe("#a5b4fc");

      for (const darkOrBrandSurface of [
        "#026597",
        "#1e293b",
        "#0f172a",
        "#090d16",
      ]) {
        const dualRingContrast = Math.max(
          contrastRatio(darkInnerHaloHex, darkOrBrandSurface),
          contrastRatio(darkOuterOutlineHex, darkOrBrandSurface)
        );
        expect(
          dualRingContrast,
          `Dark-theme dual focus ring (${darkInnerHaloHex} + ${darkOuterOutlineHex}) on ${darkOrBrandSurface} achieved ${dualRingContrast.toFixed(2)}:1 (< 3:1)`
        ).toBeGreaterThanOrEqual(6.34);
      }

      // Dark-theme outer accent (#a5b4fc) also independently exceeds 3:1 against dark surfaces
      for (const darkSurface of ["#1e293b", "#0f172a", "#090d16"]) {
        expect(
          contrastRatio(darkOuterOutlineHex, darkSurface)
        ).toBeGreaterThanOrEqual(3);
      }

      // Inverse focus-ring token (#a5b4fc) independently achieves >= 3:1 on dark & active toolbar surfaces without relying on the inner halo
      const lightInverseRingHex = tokens.get(
        "--semantic-color-focus-ring-inverse"
      );
      const darkInverseRingHex = darkTokens.get(
        "--semantic-color-focus-ring-inverse"
      );
      expect(lightInverseRingHex).toBe("#a5b4fc");
      expect(darkInverseRingHex).toBe("#a5b4fc");
      expect(tokens.get("--focus-ring-width")).toBe("3px");
      expect(tokens.get("--focus-ring-offset")).toBe("2px");

      const ratioSlate900 = contrastRatio(lightInverseRingHex, "#0f172a");
      const ratioSlate800 = contrastRatio(lightInverseRingHex, "#1e293b");
      const ratioBrandActive = contrastRatio(lightInverseRingHex, "#026597");
      expect(ratioSlate900).toBeGreaterThanOrEqual(3);
      expect(Number(ratioSlate900.toFixed(2))).toBe(8.96);
      expect(ratioSlate800).toBeGreaterThanOrEqual(3);
      expect(Number(ratioSlate800.toFixed(2))).toBe(7.34);
      expect(ratioBrandActive).toBeGreaterThanOrEqual(3);
      expect(Number(ratioBrandActive.toFixed(2))).toBe(3.18);

      // Verify tokens.css defines .focus-ring-inset and avoids !important on :focus-visible and forced-colors rules
      expect(tokensContent).toContain(".focus-ring-inset:focus-visible");
      expect(tokensContent).toContain("outline-offset: -3px");
      expect(tokensContent).toContain("inset 0 0 0 5px");
      const uncommentedTokens = tokensContent.replace(/\/\*[\s\S]*?\*\//g, "");
      const focusVisibleBlocks =
        uncommentedTokens.match(/[^{}]*:focus-visible[^{]*\{[^}]*\}/g) || [];
      expect(focusVisibleBlocks.length).toBeGreaterThan(0);
      for (const block of focusVisibleBlocks) {
        expect(block).not.toContain("!important");
      }
    });

    it("maintains 100% 1:1 parity across :root, :root[data-theme='dark'], and @media (prefers-color-scheme: dark) (:root:not([data-theme='light']), :root[data-theme='auto']) for every color and shadow token (ADR-2675 / ADR-2690)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      function extractRawBlockMap(headerRegex) {
        const headerMatch = tokensContent.match(headerRegex);
        expect(headerMatch, `Missing block ${headerRegex}`).not.toBeNull();
        const startBrace = tokensContent.indexOf("{", headerMatch.index);
        let depth = 0;
        let endBrace = startBrace;
        for (let i = startBrace; i < tokensContent.length; i++) {
          if (tokensContent[i] === "{") depth++;
          else if (tokensContent[i] === "}") {
            depth--;
            if (depth === 0) {
              endBrace = i;
              break;
            }
          }
        }
        const cleanBody = tokensContent
          .slice(startBrace + 1, endBrace)
          .replace(/\/\*[\s\S]*?\*\//g, "");
        const map = new Map();
        for (const decl of cleanBody.matchAll(
          /(--[a-zA-Z0-9_-]+)\s*:\s*([^;]+);/g
        )) {
          map.set(decl[1], decl[2].trim());
        }
        return map;
      }

      expect(tokensContent).toMatch(
        /:root:not\(\[data-theme="light"\]\),\s*:root\[data-theme="auto"\]\s*\{/
      );
      expect(tokensContent).toMatch(
        /html\[data-theme="dark"\],\s*html\.dark\s*\{\s*color-scheme:\s*dark;/
      );
      expect(tokensContent).toMatch(
        /html:not\(\[data-theme="light"\]\),\s*html\[data-theme="auto"\]\s*\{\s*color-scheme:\s*dark;/
      );
      expect(tokensContent).toMatch(
        /\.clinical-input\s+\.clinical-input-control\s*\{[\s\S]*?transition:[^;]*\bcolor\s+0\.2s\b/
      );

      const rootRaw = extractRawBlockMap(/:root\s*\{/);
      const darkRaw = extractRawBlockMap(/:root\[data-theme="dark"\][^{]*\{/);
      const autoRaw = extractRawBlockMap(
        /:root:not\(\[data-theme="light"\]\),\s*:root\[data-theme="auto"\]\s*\{/
      );

      // Exact 1:1 key & value parity between explicit dark and system-auto dark blocks
      expect([...darkRaw.keys()].sort()).toEqual([...autoRaw.keys()].sort());
      for (const [key, darkVal] of darkRaw.entries()) {
        expect(autoRaw.get(key), `Auto mismatch for ${key}`).toBe(darkVal);
      }

      // Every color, badge, inverse chrome, watermark, shadow, and color-alias token in :root must have dark & auto overrides
      const invariantPrefixes = [
        "--radius-",
        "--spacing-",
        "--font-",
        "--breakpoint-",
        "--touch-target-",
        "--control-target-",
        "--drawer-width-",
        "--safe-area-inset-",
        "--overlay-",
        "--semantic-radius-",
        "--semantic-border-radius-",
        "--semantic-font-",
        "--semantic-spacing-",
        "--semantic-touch-target-",
        "--semantic-control-target-",
        "--semantic-drawer-width-",
        "--semantic-safe-area-inset-",
        "--semantic-overlay-",
        "--transition-",
      ];

      const unmappedDarkTokens = [];
      for (const key of rootRaw.keys()) {
        if (key === "--font") continue;
        if (invariantPrefixes.some((p) => key.startsWith(p))) continue;
        if (!darkRaw.has(key) || !autoRaw.has(key)) {
          unmappedDarkTokens.push(key);
        }
      }
      expect(unmappedDarkTokens).toEqual([]);
    });

    it("delivers >= 4.5:1 dark-mode text, badge, and solid-fill contrast and >= 3:1 dark control border contrast across #0f172a, #1e293b, and #090d16 (ADR-2675)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      const darkTokens = parseThemeOverlayTokens(
        tokensContent,
        /:root\[data-theme="dark"\][^{]*\{([\s\S]*?)\}/,
        tokens
      );
      const darkSurfaces = ["#0f172a", "#1e293b", "#090d16"];

      const darkTextTokens = [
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

      for (const tokenName of darkTextTokens) {
        const fgHex = darkTokens.get(tokenName);
        for (const bgHex of darkSurfaces) {
          const ratio = contrastRatio(fgHex, bgHex);
          expect(
            ratio,
            `Dark ${tokenName} (${fgHex}) on ${bgHex} achieved ${ratio.toFixed(2)}:1 (< 4.5:1)`
          ).toBeGreaterThanOrEqual(4.5);
        }
      }

      const darkBadgeAndFillPairs = [
        ["--semantic-badge-draft-text", "--semantic-badge-draft-bg"],
        ["--semantic-badge-verified-text", "--semantic-badge-verified-bg"],
        ["--semantic-badge-queried-text", "--semantic-badge-queried-bg"],
        ["--semantic-badge-candidate-text", "--semantic-badge-candidate-bg"],
        [
          "--semantic-badge-in-progress-text",
          "--semantic-badge-in-progress-bg",
        ],
        ["--semantic-badge-regulatory-text", "--semantic-badge-regulatory-bg"],
        ["--semantic-badge-frozen-text", "--semantic-badge-frozen-bg"],
        ["--semantic-badge-signed-text", "--semantic-badge-signed-bg"],
        ["--semantic-badge-locked-text", "--semantic-badge-locked-bg"],
        ["--semantic-badge-warning-text", "--semantic-badge-warning-bg"],
        ["--semantic-badge-error-text", "--semantic-badge-error-bg"],
        ["--semantic-color-info", "--semantic-color-info-bg"],
        ["--semantic-color-info", "--semantic-color-info-bg-soft"],
        ["--semantic-color-info", "--semantic-color-info-light"],
        ["--semantic-color-primary", "--semantic-color-primary-light"],
        ["--semantic-color-text-on-primary", "--semantic-color-primary"],
        ["--semantic-color-text-on-accent", "--semantic-color-accent"],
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
        ["--semantic-color-text-on-ai", "--semantic-color-ai"],
        ["--semantic-color-text-on-status", "--semantic-color-success"],
        ["--semantic-color-text-on-status", "--semantic-color-warning"],
        ["--semantic-color-text-on-status", "--semantic-color-error"],
      ];

      for (const [fgToken, bgToken] of darkBadgeAndFillPairs) {
        const fgHex = darkTokens.get(fgToken);
        const bgHex = darkTokens.get(bgToken);
        const ratio = contrastRatio(fgHex, bgHex);
        expect(
          ratio,
          `Dark ${fgToken} (${fgHex}) on ${bgToken} (${bgHex}) achieved ${ratio.toFixed(2)}:1 (< 4.5:1)`
        ).toBeGreaterThanOrEqual(4.5);
      }

      const darkControlBorderHex = darkTokens.get(
        "--semantic-color-border-control"
      );
      for (const bgHex of darkSurfaces) {
        expect(
          contrastRatio(darkControlBorderHex, bgHex),
          `Dark --semantic-color-border-control (${darkControlBorderHex}) on ${bgHex}`
        ).toBeGreaterThanOrEqual(3);
      }
    });

    it("delivers >= 3:1 non-text accent border contrast and >= 4.5:1 text contrast for edited rows and Unsaved badges across light and dark themes (SC 1.4.3 / SC 1.4.11)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      const darkTokens = parseThemeOverlayTokens(
        tokensContent,
        /:root\[data-theme="dark"\][\s\S]*?\{([\s\S]*?)\}/,
        tokens
      );
      const autoDarkTokens = parseThemeOverlayTokens(
        tokensContent,
        /:root\[data-theme="auto"\]\s*\{([\s\S]*?)\}/,
        tokens
      );

      const rowForegroundTokens = [
        "--semantic-color-text",
        "--semantic-color-text-muted",
        "--semantic-color-text-secondary",
        "--semantic-color-interactive-primary",
        "--semantic-color-error",
      ];

      for (const [themeName, themeMap, adjacentSurfaces] of [
        ["light", tokens, ["#ffffff", "#f8fafc"]],
        ["dark", darkTokens, ["#0f172a", "#1e293b"]],
        ["auto-dark", autoDarkTokens, ["#0f172a", "#1e293b"]],
      ]) {
        const editedBg = themeMap.get("--semantic-color-edited-row-bg");
        const editedBorder = themeMap.get("--semantic-color-edited-row-border");
        const unsavedBg = themeMap.get("--semantic-badge-unsaved-bg");
        const unsavedText = themeMap.get("--semantic-badge-unsaved-text");
        const unsavedBorder = themeMap.get("--semantic-badge-unsaved-border");
        const controlBorder = themeMap.get("--semantic-color-border-control");

        expect(editedBg, `${themeName} edited row bg defined`).toBeDefined();
        expect(
          editedBorder,
          `${themeName} edited row border defined`
        ).toBeDefined();
        expect(
          unsavedBg,
          `${themeName} unsaved badge bg defined`
        ).toBeDefined();
        expect(
          unsavedText,
          `${themeName} unsaved badge text defined`
        ).toBeDefined();
        expect(
          unsavedBorder,
          `${themeName} unsaved badge border defined`
        ).toBeDefined();

        // 3:1 non-text contrast for edited-row accent border against edited surface and adjacent table surfaces
        for (const surface of [editedBg, ...adjacentSurfaces]) {
          const borderRatio = contrastRatio(editedBorder, surface);
          expect(
            borderRatio,
            `${themeName} --semantic-color-edited-row-border (${editedBorder}) on ${surface} achieved ${borderRatio.toFixed(2)}:1 (< 3:1)`
          ).toBeGreaterThanOrEqual(3);

          const badgeBorderRatio = contrastRatio(unsavedBorder, surface);
          expect(
            badgeBorderRatio,
            `${themeName} --semantic-badge-unsaved-border (${unsavedBorder}) on ${surface} achieved ${badgeBorderRatio.toFixed(2)}:1 (< 3:1)`
          ).toBeGreaterThanOrEqual(3);
        }

        // Control border inside edited row also maintains >= 3:1 contrast
        expect(
          contrastRatio(controlBorder, editedBg),
          `${themeName} --semantic-color-border-control (${controlBorder}) on edited row (${editedBg})`
        ).toBeGreaterThanOrEqual(3);

        // 4.5:1 normal-text contrast for all row text tokens on edited row surface
        for (const fgToken of rowForegroundTokens) {
          const fgHex = themeMap.get(fgToken);
          const textRatio = contrastRatio(fgHex, editedBg);
          expect(
            textRatio,
            `${themeName} ${fgToken} (${fgHex}) on --semantic-color-edited-row-bg (${editedBg}) achieved ${textRatio.toFixed(2)}:1 (< 4.5:1)`
          ).toBeGreaterThanOrEqual(4.5);
        }

        // 4.5:1 normal-text contrast for Unsaved badge label on its badge background
        const unsavedTextRatio = contrastRatio(unsavedText, unsavedBg);
        expect(
          unsavedTextRatio,
          `${themeName} --semantic-badge-unsaved-text (${unsavedText}) on --semantic-badge-unsaved-bg (${unsavedBg}) achieved ${unsavedTextRatio.toFixed(2)}:1 (< 4.5:1)`
        ).toBeGreaterThanOrEqual(4.5);
      }
    });

    it("delivers >= 3:1 non-text contrast for AI, info, warning, success, and error border tokens across light and dark modes while preserving subtle passive --semantic-color-border (SC 1.4.11 / ADR-2690)", () => {
      const tokensContent = fs.readFileSync(tokensPath, "utf-8");
      const darkTokens = parseThemeOverlayTokens(
        tokensContent,
        /:root\[data-theme="dark"\][\s\S]*?\{([\s\S]*?)\}/,
        tokens
      );

      expect(tokens.get("--semantic-color-border")).toBe("#e2e8f0");
      expect(darkTokens.get("--semantic-color-border")).toBe("#334155");

      const semanticBorderPairs = [
        [
          "--semantic-color-ai-border",
          ["--semantic-color-ai-bg", "--semantic-color-surface"],
        ],
        [
          "--semantic-color-info-border",
          [
            "--semantic-color-info-bg",
            "--semantic-color-info-bg-soft",
            "--semantic-color-surface",
          ],
        ],
        [
          "--semantic-color-info-border-accent",
          ["--semantic-color-info-bg", "--semantic-color-surface"],
        ],
        [
          "--semantic-color-divider-accent",
          ["--semantic-color-surface", "--semantic-color-surface-subtle"],
        ],
        [
          "--semantic-color-warning-border",
          [
            "--semantic-color-warning-bg",
            "--semantic-color-warning-bg-soft",
            "--semantic-color-surface",
          ],
        ],
        [
          "--semantic-color-warning-border-strong",
          ["--semantic-color-warning-bg", "--semantic-color-surface"],
        ],
        [
          "--semantic-color-success-border",
          [
            "--semantic-color-success-bg",
            "--semantic-color-success-bg-soft",
            "--semantic-color-surface",
          ],
        ],
        [
          "--semantic-color-success-border-soft",
          ["--semantic-color-success-bg-soft", "--semantic-color-surface"],
        ],
        [
          "--semantic-color-error-border",
          [
            "--semantic-color-error-bg",
            "--semantic-color-error-bg-soft",
            "--semantic-color-surface",
          ],
        ],
        [
          "--semantic-color-error-border-soft",
          ["--semantic-color-error-bg-soft", "--semantic-color-surface"],
        ],
      ];

      for (const [modeName, themeMap] of [
        ["light", tokens],
        ["dark", darkTokens],
      ]) {
        for (const [borderToken, bgTokens] of semanticBorderPairs) {
          const borderHex = themeMap.get(borderToken);
          expect(
            borderHex,
            `${modeName} ${borderToken} must be defined`
          ).toBeDefined();
          for (const bgToken of bgTokens) {
            const bgHex = themeMap.get(bgToken);
            const ratio = contrastRatio(borderHex, bgHex);
            expect(
              ratio,
              `${modeName} ${borderToken} (${borderHex}) on ${bgToken} (${bgHex}) achieved ${ratio.toFixed(2)}:1 (< 3.0:1)`
            ).toBeGreaterThanOrEqual(3);
          }
        }
      }
    });
  });

  describe("ESLint Static Token Enforcement Gates", () => {
    it("rejects hardcoded hex colors and undefined CSS variables across Vue templates, Vue <style> blocks, and .css stylesheets", async () => {
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const [vueResult] = await eslint.lintText(
        `<template>\n  <div style="color: #ff00aa; background: var(--nonexistent-token)">Test</div>\n</template>\n<style scoped>\n.box {\n  border-color: #123456;\n  color: var(--missing-style-var);\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "apps/web/src/components/LintGateProbe.vue"
          ),
        }
      );
      const vueRules = vueResult.messages.map((m) => m.ruleId);
      expect(vueRules).toContain("custom-vue/no-inline-hex");
      expect(vueRules).toContain("custom-vue/no-undefined-css-vars");
      expect(
        vueResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-inline-hex"
        )
      ).toHaveLength(2);
      expect(
        vueResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-undefined-css-vars"
        )
      ).toHaveLength(2);

      const [cssResult] = await eslint.lintText(
        `.probe {\n  color: #abcdef;\n  background-color: var(--undefined-sheet-token);\n}\n`,
        {
          filePath: path.join(repoRoot, "apps/web/src/probe.css"),
        }
      );
      const cssRules = cssResult.messages.map((m) => m.ruleId);
      expect(cssRules).toContain("custom-vue/no-inline-hex");
      expect(cssRules).toContain("custom-vue/no-undefined-css-vars");
    });

    it("rejects <script>, .ts, and CSS rgba()/hsl()/white/black color literals while allowing DOM ID selectors (ADR-2675)", async () => {
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const [scriptVueResult] = await eslint.lintText(
        `<template>\n  <div id="add-participant-code">{{ label }}</div>\n</template>\n<script setup lang="ts">\nconst label = "Ready";\nconst badHex = "#38bdf8";\nconst badRgba = "rgba(15, 23, 42, 0.5)";\ndocument.querySelector("#add-participant-code");\n</script>\n<style scoped>\n.panel {\n  background: rgba(255, 255, 255, 0.8);\n  color: white;\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "apps/web/src/components/ScriptColorProbe.vue"
          ),
        }
      );
      expect(
        scriptVueResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-inline-hex"
        )
      ).toHaveLength(4);

      const [tsResult] = await eslint.lintText(
        `export const ACCENT = "#026597";\nexport const TINT = "hsl(210, 50%, 40%)";\nexport const SELECTOR = "#btn-submit";\n`,
        {
          filePath: path.join(repoRoot, "apps/web/src/utils/colorProbe.ts"),
        }
      );
      expect(
        tsResult.messages.filter((m) => m.ruleId === "custom-vue/no-inline-hex")
      ).toHaveLength(2);

      const [cssFnResult] = await eslint.lintText(
        `.backdrop {\n  background-color: hsla(220, 40%, 10%, 0.6);\n  border-color: black;\n}\n`,
        {
          filePath: path.join(repoRoot, "apps/subject-portal/src/probe.css"),
        }
      );
      expect(
        cssFnResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-inline-hex"
        )
      ).toHaveLength(2);
    });

    it("rejects synthetic Vue and CSS fixtures with bare outline: none / outline: 0 without :focus-visible while permitting :focus:not(:focus-visible)", async () => {
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const [badVueResult] = await eslint.lintText(
        `<template>\n  <button type="button" style="outline: none">Action</button>\n</template>\n<style scoped>\n.suppressed-btn {\n  outline: none;\n}\n.suppressed-input:focus {\n  outline: 0;\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "apps/web/src/components/FocusSuppressionProbe.vue"
          ),
        }
      );
      const badVueFocusMsgs = badVueResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
      );
      expect(badVueFocusMsgs).toHaveLength(3);

      const [badCssResult] = await eslint.lintText(
        `.toolbar-select {\n  outline: none;\n}\n.btn-compact:focus {\n  outline-width: 0;\n}\n`,
        {
          filePath: path.join(repoRoot, "apps/web/src/focus-probe.css"),
        }
      );
      const badCssFocusMsgs = badCssResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
      );
      expect(badCssFocusMsgs).toHaveLength(2);

      const [allowedVueResult] = await eslint.lintText(
        `<template>\n  <div class="dialog-panel" tabindex="-1">Dialog</div>\n</template>\n<style scoped>\n.dialog-panel:focus:not(:focus-visible) {\n  outline: none;\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "packages/ui/src/components/clinical/AllowedDialogProbe.vue"
          ),
        }
      );
      expect(
        allowedVueResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
        )
      ).toHaveLength(0);
    });

    it("rejects synthetic Vue and CSS fixtures with transition: all or transition-property: all while permitting explicit non-focus transitions", async () => {
      const eslint = new ESLint({
        cwd: repoRoot,
        overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
      });

      const [badVueResult] = await eslint.lintText(
        `<template>\n  <button type="button" style="transition: all 0.15s ease">Save</button>\n  <div :style="{ transition: 'all 0.2s ease-in-out' }">Card</div>\n</template>\n<style scoped>\n.btn-probe {\n  transition: all 0.2s ease;\n}\n.chip-probe {\n  transition-property: opacity, all;\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "apps/web/src/components/TransitionAllProbe.vue"
          ),
        }
      );
      const badVueMsgs = badVueResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-transition-all"
      );
      expect(badVueMsgs).toHaveLength(4);

      const [badCssResult] = await eslint.lintText(
        `.nav-btn {\n  transition: all 150ms cubic-bezier(0.4, 0, 0.2, 1);\n}\n.card {\n  transition-property: all;\n}\n`,
        {
          filePath: path.join(repoRoot, "apps/web/src/transition-probe.css"),
        }
      );
      const badCssMsgs = badCssResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-transition-all"
      );
      expect(badCssMsgs).toHaveLength(2);

      const [validVueResult] = await eslint.lintText(
        `<template>\n  <button type="button" style="transition: background-color 0.15s ease, border-color 0.15s ease">Save</button>\n</template>\n<style scoped>\n.btn-explicit {\n  transition:\n    background-color 0.15s ease,\n    color 0.15s ease,\n    border-color 0.15s ease;\n}\n</style>\n`,
        {
          filePath: path.join(
            repoRoot,
            "apps/web/src/components/ExplicitTransitionProbe.vue"
          ),
        }
      );
      expect(
        validVueResult.messages.filter(
          (m) => m.ruleId === "custom-vue/no-transition-all"
        )
      ).toHaveLength(0);
    });
  });
});
