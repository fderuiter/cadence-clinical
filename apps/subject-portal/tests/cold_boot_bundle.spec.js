import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { beforeAll, describe, expect, it } from "vitest";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PORTAL_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(PORTAL_ROOT, "vite.config.js");

const MAX_COLD_BOOT_RAW_BYTES = Math.floor(465 * 1024);
const MAX_COLD_BOOT_GZIP_BYTES = Math.floor(150 * 1024);
const MAX_COLD_BOOT_CSS_BYTES = Math.floor(140 * 1024);
const MAX_COLD_BOOT_LUCIDE_RENDERED_BYTES = Math.floor(12 * 1024);
const MAX_ENTRY_CHUNK_RAW_BYTES = Math.floor(320 * 1024);
const MAX_LAZY_CHUNK_RAW_BYTES = Math.floor(90 * 1024);
const MAX_TOTAL_JS_RAW_BYTES = Math.floor(490 * 1024);
const MAX_TOTAL_NODE_MODULES_RENDERED_BYTES = Math.floor(365 * 1024);

// Exact cold-boot icon allowlist: 11 shellIcons.js icons (ADR-2679) + 2 portal shell icons (wallet, external-link)
// + the 3 direct inline SVG icons used by tasks.js and clinical-fields.js (circle-check, message-square, triangle-alert).
const EXPECTED_COLD_BOOT_LUCIDE_ICONS = [
  "bell",
  "circle-check",
  "circle-question-mark",
  "external-link",
  "eye-off",
  "globe",
  "info",
  "menu",
  "message-square",
  "monitor",
  "moon",
  "search",
  "sun",
  "triangle-alert",
  "wallet",
  "x",
];

const FORBIDDEN_PROD_PATTERNS = [
  { label: "axe-core", pattern: /(?:^|\/)axe-core(?:\/|$)/ },
  { label: "msw", pattern: /node_modules\/msw\// },
  { label: "fake-indexeddb", pattern: /(?:^|\/)fake-indexeddb(?:\/|$)/ },
  {
    label: "packages/demo-fixtures",
    pattern: /packages\/demo-fixtures\//,
  },
];

function extractInitialJsAssetsFromHtml(html, knownChunkNames) {
  const assetRefs = new Set();
  const scriptRe = /<script\b[^>]*\bsrc=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadRe =
    /<link\b[^>]*\brel=["']modulepreload["'][^>]*\bhref=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadHrefFirstRe =
    /<link\b[^>]*\bhref=["']([^"']+\.js)["'][^>]*\brel=["']modulepreload["'][^>]*>/gi;

  for (const re of [scriptRe, preloadRe, preloadHrefFirstRe]) {
    let match;
    while ((match = re.exec(html)) !== null) {
      const rawRef = match[1].replace(/^\.?\//, "");
      if (rawRef.endsWith("theme-bootstrap.js")) {
        continue;
      }
      if (knownChunkNames.has(rawRef)) {
        assetRefs.add(rawRef);
        continue;
      }
      const matchedName = Array.from(knownChunkNames).find((fileName) =>
        rawRef.endsWith(`/${fileName}`)
      );
      if (matchedName) {
        assetRefs.add(matchedName);
      }
    }
  }
  return Array.from(assetRefs);
}

function collectStaticClosure(seedFiles, chunksByFile) {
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

  const cssFiles = new Set();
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
    for (const [rawModId, modInfo] of Object.entries(chunk.modules)) {
      const modId = rawModId.replace(/\\/g, "/");
      moduleIds.push(modId);
      if (modId.includes("lucide-vue-next")) {
        lucideRenderedBytes += modInfo.renderedLength ?? 0;
      }
    }
  }

  return { jsFiles, cssFiles, moduleIds, lucideRenderedBytes };
}

function measureJsBytes(fileNames, chunksByFile) {
  let rawBytes = 0;
  let gzipBytes = 0;
  for (const fileName of fileNames) {
    const chunk = chunksByFile.get(fileName);
    const codeBuffer = Buffer.from(chunk.code, "utf8");
    rawBytes += codeBuffer.byteLength;
    gzipBytes += zlib.gzipSync(codeBuffer).byteLength;
  }
  return { rawBytes, gzipBytes };
}

function measureCssBytes(fileNames, assetsByFile) {
  let rawBytes = 0;
  for (const fileName of fileNames) {
    const asset = assetsByFile.get(fileName);
    expect(asset, `Expected CSS output asset for ${fileName}`).toBeDefined();
    const buf =
      typeof asset.source === "string"
        ? Buffer.from(asset.source, "utf8")
        : Buffer.from(asset.source);
    rawBytes += buf.byteLength;
  }
  return rawBytes;
}

describe("apps/subject-portal cold-boot bundle budget & icon isolation", () => {
  let snapshot;

  beforeAll(async () => {
    const previousNodeEnv = process.env.NODE_ENV;
    const previousDemoMode = process.env.VITE_DEMO_MODE;
    process.env.NODE_ENV = "production";
    delete process.env.VITE_DEMO_MODE;

    let result;
    try {
      result = await build({
        root: PORTAL_ROOT,
        configFile: VITE_CONFIG_PATH,
        mode: "production",
        logLevel: "silent",
        define: {
          "process.env.NODE_ENV": JSON.stringify("production"),
        },
        build: {
          write: false,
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

    const initialJsFiles = extractInitialJsAssetsFromHtml(
      htmlSource,
      new Set(chunksByFile.keys())
    );
    expect(initialJsFiles.length).toBeGreaterThan(0);

    const bootClosure = collectStaticClosure(initialJsFiles, chunksByFile);
    snapshot = {
      htmlSource,
      chunksByFile,
      assetsByFile,
      bootClosure,
    };
  }, 60_000);

  it("enforces cold-boot raw, gzip, CSS, and lucide-vue-next byte limits while keeping routeIcons.js lazy", () => {
    const { chunksByFile, assetsByFile, bootClosure, htmlSource } = snapshot;
    const { rawBytes, gzipBytes } = measureJsBytes(
      bootClosure.jsFiles,
      chunksByFile
    );
    const bootCssBytes = measureCssBytes(bootClosure.cssFiles, assetsByFile);

    expect(rawBytes).toBeLessThanOrEqual(MAX_COLD_BOOT_RAW_BYTES);
    expect(gzipBytes).toBeLessThanOrEqual(MAX_COLD_BOOT_GZIP_BYTES);
    expect(bootCssBytes).toBeLessThanOrEqual(MAX_COLD_BOOT_CSS_BYTES);
    expect(bootClosure.lucideRenderedBytes).toBeLessThanOrEqual(
      MAX_COLD_BOOT_LUCIDE_RENDERED_BYTES
    );

    expect(htmlSource).not.toMatch(/routeIcons/i);

    const routeIconModulesInBoot = bootClosure.moduleIds.filter((id) =>
      id.split("?", 1)[0].endsWith("packages/ui/src/icons/routeIcons.js")
    );
    expect(
      routeIconModulesInBoot,
      "Cold-boot static closure must contain 0 B of packages/ui/src/icons/routeIcons.js"
    ).toEqual([]);

    const clinicalIconModulesInBoot = bootClosure.moduleIds.filter((id) =>
      id.split("?", 1)[0].endsWith("packages/ui/src/icons/clinicalIcons.js")
    );
    expect(
      clinicalIconModulesInBoot,
      "Cold-boot static closure must contain 0 B of packages/ui/src/icons/clinicalIcons.js"
    ).toEqual([]);

    expect(
      bootClosure.moduleIds.some((id) =>
        id
          .split("?", 1)[0]
          .endsWith("packages/ui/src/icons/renderClinicalIconSvg.js")
      )
    ).toBe(true);

    const bootLucideIconSlugs = bootClosure.moduleIds
      .map((id) => {
        const match = /lucide-vue-next\/dist\/esm\/icons\/([^/.]+)\.js$/.exec(
          id.split("?", 1)[0]
        );
        return match ? match[1] : null;
      })
      .filter((slug) => slug !== null)
      .sort();

    expect(bootLucideIconSlugs).toEqual(EXPECTED_COLD_BOOT_LUCIDE_ICONS);

    const lazyRouteIconChunks = Array.from(chunksByFile.keys()).filter((name) =>
      name.includes("routeIcons")
    );
    expect(lazyRouteIconChunks.length).toBeGreaterThan(0);
    for (const chunkName of lazyRouteIconChunks) {
      expect(bootClosure.jsFiles.has(chunkName)).toBe(false);
    }
  });

  it("enforces per-chunk byte caps, node_modules limits, and zero demo/test contamination across all chunks", () => {
    const { chunksByFile } = snapshot;

    let totalJsRawBytes = 0;
    let totalNodeModulesRenderedBytes = 0;
    const allModuleIds = [];

    for (const [fileName, chunk] of chunksByFile.entries()) {
      const chunkBytes = Buffer.byteLength(chunk.code, "utf8");
      totalJsRawBytes += chunkBytes;

      const chunkCap = chunk.isEntry
        ? MAX_ENTRY_CHUNK_RAW_BYTES
        : MAX_LAZY_CHUNK_RAW_BYTES;
      expect(
        chunkBytes,
        `Chunk ${fileName} (${chunkBytes} B) exceeds cap (${chunkCap} B)`
      ).toBeLessThanOrEqual(chunkCap);

      for (const [rawModId, modInfo] of Object.entries(chunk.modules)) {
        const modId = rawModId.replace(/\\/g, "/");
        allModuleIds.push(modId);
        if (modId.includes("/node_modules/")) {
          totalNodeModulesRenderedBytes += modInfo.renderedLength ?? 0;
        }
      }
    }

    expect(totalJsRawBytes).toBeLessThanOrEqual(MAX_TOTAL_JS_RAW_BYTES);
    expect(totalNodeModulesRenderedBytes).toBeLessThanOrEqual(
      MAX_TOTAL_NODE_MODULES_RENDERED_BYTES
    );

    for (const { label, pattern } of FORBIDDEN_PROD_PATTERNS) {
      const offending = allModuleIds.filter((id) => pattern.test(id));
      expect(
        offending,
        `Non-demo subject-portal bundle must contain 0 B of ${label}, found in: ${offending.join(", ")}`
      ).toEqual([]);
    }
  });
});
