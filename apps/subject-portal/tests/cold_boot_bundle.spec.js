import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { beforeAll, describe, expect, it } from "vitest";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PORTAL_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(PORTAL_ROOT, "vite.config.js");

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
  let vectorIconRenderedBytes = 0;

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
      if (
        normalizedId.includes("/packages/ui/src/icons/vectors/") ||
        normalizedId.endsWith(
          "/packages/ui/src/icons/createClinicalVectorIcon.js"
        )
      ) {
        vectorIconRenderedBytes += info.renderedLength ?? 0;
      }
    }
  }

  return { jsFiles, cssFiles, moduleIds, vectorIconRenderedBytes };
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

  it("excludes lucide-vue-next, routeIcons.js, and clinicalIcons.js from cold-boot JS and enforces raw, gzip, CSS, per-chunk, and vector icon byte limits", () => {
    const { chunksByFile, assetsByFile, bootClosure } = prodSnapshot;

    const allProdModuleIds = Array.from(chunksByFile.values()).flatMap(
      (chunk) => Object.keys(chunk.modules).map((id) => id.replace(/\\/g, "/"))
    );
    expect(
      allProdModuleIds.filter((id) => id.includes("lucide-vue-next"))
    ).toEqual([]);

    // 1. Cold-boot JS must exclude routeIcons.js, clinicalIcons.js, keycloak-js, and MSW.
    const forbiddenBootSuffixes = [
      "/packages/ui/src/icons/routeIcons.js",
      "/packages/ui/src/icons/clinicalIcons.js",
      "/mocks/browser.js",
    ];
    for (const suffix of forbiddenBootSuffixes) {
      const offending = bootClosure.moduleIds.filter((id) =>
        id.split("?", 1)[0].endsWith(suffix)
      );
      expect(
        offending,
        `Subject-portal cold-boot closure must contain 0 B of ${suffix}, found in: ${offending.join(", ")}`
      ).toEqual([]);
    }
    expect(
      bootClosure.moduleIds.filter((id) =>
        /(?:^|\/)keycloak-js(?:\/|$)/.test(id)
      )
    ).toEqual([]);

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

    expect(bootJs.rawBytes).toBeLessThanOrEqual(460 * 1024);
    expect(bootJs.gzipBytes).toBeLessThanOrEqual(150 * 1024);
    expect(bootCss.rawBytes).toBeLessThanOrEqual(140 * 1024);
    expect(bootCss.gzipBytes).toBeLessThanOrEqual(24 * 1024);
    expect(bootClosure.vectorIconRenderedBytes).toBeLessThanOrEqual(12 * 1024);

    // 3. Enforce per-chunk raw byte limits across 100% of production chunks.
    let totalProdJsBytes = 0;
    for (const [fileName, chunk] of chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalProdJsBytes += rawBytes;
      expect(
        rawBytes,
        `Subject-portal production chunk ${fileName} (${rawBytes} B) exceeded 320 KiB cap`
      ).toBeLessThanOrEqual(320 * 1024);
    }
    expect(totalProdJsBytes).toBeLessThanOrEqual(520 * 1024);
  });

  it("keeps routeIcons.js and MSW worker chunk outside cold boot and enforces byte caps in demo builds", () => {
    const { chunksByFile, assetsByFile, bootClosure } = demoSnapshot;

    expect(
      bootClosure.moduleIds.filter((id) =>
        id.split("?", 1)[0].endsWith("/packages/ui/src/icons/routeIcons.js")
      )
    ).toEqual([]);
    expect(
      bootClosure.moduleIds.filter((id) =>
        id.split("?", 1)[0].endsWith("/src/mocks/browser.js")
      )
    ).toEqual([]);

    const bootJs = measureChunks(bootClosure.jsFiles, chunksByFile);
    const bootCss = measureAssets(bootClosure.cssFiles, assetsByFile);

    const allDemoModuleIds = Array.from(chunksByFile.values()).flatMap(
      (chunk) => Object.keys(chunk.modules).map((id) => id.replace(/\\/g, "/"))
    );
    expect(
      allDemoModuleIds.filter((id) => id.includes("lucide-vue-next"))
    ).toEqual([]);

    expect(bootJs.rawBytes).toBeLessThanOrEqual(515 * 1024);
    expect(bootJs.gzipBytes).toBeLessThanOrEqual(168 * 1024);
    expect(bootCss.rawBytes).toBeLessThanOrEqual(156 * 1024);
    expect(bootCss.gzipBytes).toBeLessThanOrEqual(28 * 1024);
    expect(bootClosure.vectorIconRenderedBytes).toBeLessThanOrEqual(16 * 1024);

    let totalDemoJsBytes = 0;
    for (const [fileName, chunk] of chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalDemoJsBytes += rawBytes;
      expect(
        rawBytes,
        `Subject-portal demo chunk ${fileName} (${rawBytes} B) exceeded 360 KiB cap`
      ).toBeLessThanOrEqual(360 * 1024);
    }
    expect(totalDemoJsBytes).toBeLessThanOrEqual(720 * 1024);
  });
});
