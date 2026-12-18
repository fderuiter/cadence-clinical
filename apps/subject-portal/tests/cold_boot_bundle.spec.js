import fs from "node:fs";
import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { beforeAll, describe, expect, it } from "vitest";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PORTAL_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(PORTAL_ROOT, "vite.config.js");
const BUNDLE_BUDGETS = JSON.parse(
  fs.readFileSync(path.resolve(PORTAL_ROOT, "bundle-budgets.json"), "utf8")
);

function extractInitialAssetsFromHtml(html, knownChunkNames, knownAssetNames) {
  const jsFiles = new Set();
  const cssFiles = new Set();

  const scriptRe = /<script\b[^>]*\bsrc=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadRe =
    /<link\b[^>]*\brel=["']modulepreload["'][^>]*\bhref=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadHrefFirstRe =
    /<link\b[^>]*\bhref=["']([^"']+\.js)["'][^>]*\brel=["']modulepreload["'][^>]*>/gi;
  const styleRe =
    /<link\b[^>]*\brel=["']stylesheet["'][^>]*\bhref=["']([^"']+\.css)["'][^>]*>/gi;
  const styleHrefFirstRe =
    /<link\b[^>]*\bhref=["']([^"']+\.css)["'][^>]*\brel=["']stylesheet["'][^>]*>/gi;

  for (const re of [scriptRe, preloadRe, preloadHrefFirstRe]) {
    let match;
    while ((match = re.exec(html)) !== null) {
      const rawRef = match[1].replace(/^\.?\//, "");
      if (knownChunkNames.has(rawRef)) {
        jsFiles.add(rawRef);
        continue;
      }
      const matched = Array.from(knownChunkNames).find((fileName) =>
        rawRef.endsWith(`/${fileName}`)
      );
      if (matched) {
        jsFiles.add(matched);
      }
    }
  }

  for (const re of [styleRe, styleHrefFirstRe]) {
    let match;
    while ((match = re.exec(html)) !== null) {
      const rawRef = match[1].replace(/^\.?\//, "");
      if (knownAssetNames.has(rawRef)) {
        cssFiles.add(rawRef);
        continue;
      }
      const matched = Array.from(knownAssetNames).find((fileName) =>
        rawRef.endsWith(`/${fileName}`)
      );
      if (matched) {
        cssFiles.add(matched);
      }
    }
  }

  return {
    jsFiles: Array.from(jsFiles),
    cssFiles: Array.from(cssFiles),
  };
}

function collectStaticClosure(seedFiles, chunksByFile, initialCssFiles) {
  const jsFiles = new Set(seedFiles);
  const queue = [...seedFiles];
  while (queue.length > 0) {
    const current = queue.shift();
    const chunk = chunksByFile.get(current);
    expect(chunk, `Expected output chunk for ${current}`).toBeDefined();
    for (const imported of chunk.imports) {
      if (imported.endsWith(".js") && !jsFiles.has(imported)) {
        jsFiles.add(imported);
        queue.push(imported);
      }
    }
  }

  const cssFiles = new Set(initialCssFiles);
  const moduleIds = [];
  let lucideRenderedBytes = 0;

  for (const fileName of jsFiles) {
    const chunk = chunksByFile.get(fileName);
    const importedCss = chunk.viteMetadata?.importedCss;
    if (importedCss) {
      for (const cssFile of importedCss) {
        cssFiles.add(cssFile);
      }
    }
    for (const [rawId, info] of Object.entries(chunk.modules)) {
      const normalizedId = rawId.replace(/\\/g, "/");
      moduleIds.push(normalizedId);
      if (normalizedId.includes("/lucide-vue-next/")) {
        lucideRenderedBytes += info.renderedLength ?? 0;
      }
    }
  }

  return { jsFiles, cssFiles, moduleIds, lucideRenderedBytes };
}

function measureChunks(fileNames, chunksByFile) {
  let rawBytes = 0;
  let gzipBytes = 0;
  for (const fileName of fileNames) {
    const chunk = chunksByFile.get(fileName);
    const buf = Buffer.from(chunk.code, "utf8");
    rawBytes += buf.byteLength;
    gzipBytes += zlib.gzipSync(buf).byteLength;
  }
  return { rawBytes, gzipBytes };
}

function measureAssets(fileNames, assetsByFile) {
  let rawBytes = 0;
  let gzipBytes = 0;
  for (const fileName of fileNames) {
    const asset = assetsByFile.get(fileName);
    expect(asset, `Expected output asset for ${fileName}`).toBeDefined();
    const buf =
      typeof asset.source === "string"
        ? Buffer.from(asset.source, "utf8")
        : Buffer.from(asset.source);
    rawBytes += buf.byteLength;
    gzipBytes += zlib.gzipSync(buf).byteLength;
  }
  return { rawBytes, gzipBytes };
}

async function buildPortalSnapshot(mode) {
  const previousNodeEnv = process.env.NODE_ENV;
  const previousDemoMode = process.env.VITE_DEMO_MODE;
  process.env.NODE_ENV = "production";
  if (mode === "demo") {
    process.env.VITE_DEMO_MODE = "true";
  } else {
    delete process.env.VITE_DEMO_MODE;
  }

  let result;
  try {
    result = await build({
      root: PORTAL_ROOT,
      configFile: VITE_CONFIG_PATH,
      mode,
      logLevel: "silent",
      define: {
        "process.env.NODE_ENV": JSON.stringify("production"),
      },
      build: {
        write: false,
        minify: true,
        cssMinify: true,
      },
    });
  } finally {
    if (previousNodeEnv === undefined) {
      delete process.env.NODE_ENV;
    } else {
      process.env.NODE_ENV = previousNodeEnv;
    }
    if (previousDemoMode === undefined) {
      delete process.env.VITE_DEMO_MODE;
    } else {
      process.env.VITE_DEMO_MODE = previousDemoMode;
    }
  }

  const outputs = Array.isArray(result) ? result : [result];
  const bundleItems = outputs.flatMap((entry) =>
    "output" in entry ? entry.output : []
  );

  const chunksByFile = new Map();
  const assetsByFile = new Map();
  for (const item of bundleItems) {
    if (item.type === "chunk") {
      chunksByFile.set(item.fileName, item);
    } else {
      assetsByFile.set(item.fileName, item);
    }
  }

  const htmlAsset = assetsByFile.get("index.html");
  expect(htmlAsset).toBeDefined();
  const htmlSource =
    typeof htmlAsset.source === "string"
      ? htmlAsset.source
      : Buffer.from(htmlAsset.source).toString("utf8");

  const initialAssets = extractInitialAssetsFromHtml(
    htmlSource,
    new Set(chunksByFile.keys()),
    new Set(assetsByFile.keys())
  );
  expect(initialAssets.jsFiles.length).toBeGreaterThan(0);

  const bootClosure = collectStaticClosure(
    initialAssets.jsFiles,
    chunksByFile,
    initialAssets.cssFiles
  );

  return {
    htmlSource,
    chunksByFile,
    assetsByFile,
    bootClosure,
  };
}

describe("apps/subject-portal cold-boot bundle budget & icon isolation", () => {
  let prodSnapshot;
  let demoSnapshot;

  beforeAll(async () => {
    prodSnapshot = await buildPortalSnapshot("production");
    demoSnapshot = await buildPortalSnapshot("demo");
  }, 60_000);

  it("excludes routeIcons.js and clinicalIcons.js from cold-boot JS and enforces raw, gzip, CSS, per-chunk, and lucide-vue-next byte limits", () => {
    const { chunksByFile, assetsByFile, bootClosure } = prodSnapshot;
    const prodBootBudget = BUNDLE_BUDGETS.coldBoot.production;
    const prodPerChunkBudget = BUNDLE_BUDGETS.perChunk.production;
    const prodAggregateBudget = BUNDLE_BUDGETS.aggregate.production;

    // 1. Cold-boot JS must exclude routeIcons.js, clinicalIcons.js, keycloak-js, and MSW.
    for (const suffix of prodBootBudget.forbiddenBootSuffixes) {
      const offending = bootClosure.moduleIds.filter((id) =>
        id.split("?", 1)[0].endsWith(suffix)
      );
      expect(
        offending,
        `Subject-portal cold-boot closure must contain 0 B of ${suffix}, found in: ${offending.join(", ")}`
      ).toEqual([]);
    }
    for (const [label, patternSource] of Object.entries(
      prodBootBudget.forbiddenBootPatterns
    )) {
      const pattern = new RegExp(patternSource);
      expect(
        bootClosure.moduleIds.filter((id) => pattern.test(id)),
        `Subject-portal cold-boot closure must contain 0 B of ${label}`
      ).toEqual([]);
    }

    // Confirm lazy routeIcons chunk exists for on-demand ClinicalIcon route rendering without entering boot.
    const allChunkNames = Array.from(chunksByFile.keys());
    const routeIconChunks = allChunkNames.filter((name) =>
      name.includes("routeIcons")
    );
    expect(routeIconChunks.length).toBeGreaterThan(0);
    for (const chunkName of routeIconChunks) {
      expect(bootClosure.jsFiles.has(chunkName)).toBe(false);
    }

    // 2. Enforce production cold-boot JS, CSS, and lucide-vue-next byte limits in memory.
    const bootJs = measureChunks(bootClosure.jsFiles, chunksByFile);
    const bootCss = measureAssets(bootClosure.cssFiles, assetsByFile);

    expect(bootJs.rawBytes).toBeLessThanOrEqual(prodBootBudget.maxRawJsBytes);
    expect(bootJs.gzipBytes).toBeLessThanOrEqual(prodBootBudget.maxGzipJsBytes);
    expect(bootCss.rawBytes).toBeLessThanOrEqual(prodBootBudget.maxRawCssBytes);
    expect(bootCss.gzipBytes).toBeLessThanOrEqual(
      prodBootBudget.maxGzipCssBytes
    );
    expect(bootClosure.lucideRenderedBytes).toBeLessThanOrEqual(
      prodBootBudget.maxLucideRenderedBytes
    );

    // 3. Enforce per-chunk raw byte limits across 100% of production chunks.
    let totalProdJsBytes = 0;
    for (const [fileName, chunk] of chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalProdJsBytes += rawBytes;
      expect(
        rawBytes,
        `Subject-portal production chunk ${fileName} (${rawBytes} B) exceeded ${prodPerChunkBudget.maxRawBytes} B cap`
      ).toBeLessThanOrEqual(prodPerChunkBudget.maxRawBytes);
    }
    expect(totalProdJsBytes).toBeLessThanOrEqual(
      prodAggregateBudget.maxTotalJsBytes
    );
  });

  it("keeps routeIcons.js and MSW worker chunk outside cold boot and enforces byte caps in demo builds", () => {
    const { chunksByFile, assetsByFile, bootClosure } = demoSnapshot;
    const demoBootBudget = BUNDLE_BUDGETS.coldBoot.demo;
    const demoPerChunkBudget = BUNDLE_BUDGETS.perChunk.demo;
    const demoAggregateBudget = BUNDLE_BUDGETS.aggregate.demo;

    for (const suffix of demoBootBudget.forbiddenBootSuffixes) {
      expect(
        bootClosure.moduleIds.filter((id) =>
          id.split("?", 1)[0].endsWith(suffix)
        ),
        `Subject-portal demo cold-boot closure must contain 0 B of ${suffix}`
      ).toEqual([]);
    }

    const bootJs = measureChunks(bootClosure.jsFiles, chunksByFile);
    const bootCss = measureAssets(bootClosure.cssFiles, assetsByFile);

    expect(bootJs.rawBytes).toBeLessThanOrEqual(demoBootBudget.maxRawJsBytes);
    expect(bootJs.gzipBytes).toBeLessThanOrEqual(demoBootBudget.maxGzipJsBytes);
    expect(bootCss.rawBytes).toBeLessThanOrEqual(demoBootBudget.maxRawCssBytes);
    expect(bootCss.gzipBytes).toBeLessThanOrEqual(
      demoBootBudget.maxGzipCssBytes
    );
    expect(bootClosure.lucideRenderedBytes).toBeLessThanOrEqual(
      demoBootBudget.maxLucideRenderedBytes
    );

    let totalDemoJsBytes = 0;
    for (const [fileName, chunk] of chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalDemoJsBytes += rawBytes;
      expect(
        rawBytes,
        `Subject-portal demo chunk ${fileName} (${rawBytes} B) exceeded ${demoPerChunkBudget.maxRawBytes} B cap`
      ).toBeLessThanOrEqual(demoPerChunkBudget.maxRawBytes);
    }
    expect(totalDemoJsBytes).toBeLessThanOrEqual(
      demoAggregateBudget.maxTotalJsBytes
    );
  });
});
