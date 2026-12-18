import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
export const UI_PACKAGE_ROOT = path.resolve(__dirname, "../..");

export function walkFiles(dir, extensions, ignoreDirs = new Set()) {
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

export function parseCssBlockVars(cssText, blockSelectorRegex) {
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

export function resolveVar(name, themeMap, seen = new Set()) {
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

export function hexToRgb(hex) {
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

export function relativeLuminance([r, g, b]) {
  const toLinear = (c) => {
    const s = c / 255;
    return s <= 0.04045 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  };
  const [R, G, B] = [toLinear(r), toLinear(g), toLinear(b)];
  return 0.2126 * R + 0.7152 * G + 0.0722 * B;
}

export function contrastRatio(hexA, hexB) {
  const l1 = relativeLuminance(hexToRgb(hexA));
  const l2 = relativeLuminance(hexToRgb(hexB));
  const lighter = Math.max(l1, l2);
  const darker = Math.min(l1, l2);
  return (lighter + 0.05) / (darker + 0.05);
}

export function extractVarUsagesWithoutFallback(text) {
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

export function parseRuleProps(cssText, selectorRegex) {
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

export function resolveCssColorExpr(expr, themeMap) {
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

export function collectDefinedCssVars(cssText) {
  const defined = new Set();
  const declRe = /(--[a-zA-Z0-9-]+)\s*:/g;
  let m;
  while ((m = declRe.exec(cssText)) !== null) {
    defined.add(m[1]);
  }
  return defined;
}

export function extractScannableColorSegments(filePath, raw) {
  if (filePath.endsWith(".css")) {
    return [raw.replace(/\/\*[\s\S]*?\*\//g, "")];
  }
  if (filePath.endsWith(".vue")) {
    const segments = [];
    for (const m of raw.matchAll(/<script\b[^>]*>([\s\S]*?)<\/script>/gi)) {
      segments.push(
        m[1].replace(/\/\*[\s\S]*?\*\//g, "").replace(/(^|[^:])\/\/.*$/gm, "$1")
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
    raw.replace(/\/\*[\s\S]*?\*\//g, "").replace(/(^|[^:])\/\/.*$/gm, "$1"),
  ];
}

export function findHardcodedColorLiterals(sourceFiles, baseDir) {
  const violations = [];
  for (const filePath of sourceFiles) {
    const raw = fs.readFileSync(filePath, "utf-8");
    const rel = path.relative(baseDir, filePath).split(path.sep).join("/");
    for (const content of extractScannableColorSegments(filePath, raw)) {
      if (/\b(?:rgba?|hsla?)\s*\(/i.test(content)) {
        violations.push(`${rel}: rgb/hsl function`);
      }
      for (const m of content.matchAll(
        /#([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})(?![0-9a-zA-Z_-])/g
      )) {
        const idx = m.index ?? 0;
        const prevChar = idx > 0 ? content[idx - 1] : "";
        if (/[0-9a-zA-Z_$/-]/.test(prevChar) || prevChar === "&") {
          continue;
        }
        violations.push(`${rel}: ${m[0]}`);
      }
    }
  }
  return violations;
}

export function loadUiDesignTokens() {
  const tokensCss = fs.readFileSync(
    path.join(UI_PACKAGE_ROOT, "tokens.css"),
    "utf8"
  );
  const responsiveCss = fs.readFileSync(
    path.join(UI_PACKAGE_ROOT, "responsive.css"),
    "utf8"
  );
  const lightTheme = parseCssBlockVars(tokensCss, /:root\s*\{/);
  const darkOverrides = parseCssBlockVars(
    tokensCss,
    /:root\[data-theme="dark"\][^{]*\{/
  );
  const darkTheme = { ...lightTheme, ...darkOverrides };
  const autoDarkOverrides = parseCssBlockVars(
    tokensCss,
    /:root:not\(\[data-theme="light"\]\),\s*:root\[data-theme="auto"\]\s*\{/
  );
  const autoDarkTheme = { ...lightTheme, ...autoDarkOverrides };
  const uiDefinedVars = collectDefinedCssVars(`${tokensCss}\n${responsiveCss}`);
  return {
    tokensCss,
    responsiveCss,
    lightTheme,
    darkOverrides,
    darkTheme,
    autoDarkOverrides,
    autoDarkTheme,
    uiDefinedVars,
  };
}
