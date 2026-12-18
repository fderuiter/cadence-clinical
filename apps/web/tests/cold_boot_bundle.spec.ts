import fs from "node:fs";
import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";
import { build, type Rollup } from "vite";
import { beforeAll, describe, expect, it } from "vitest";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const WEB_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(WEB_ROOT, "vite.config.js");

interface ByteBudgetEntry {
  maxBytes: number;
}

interface WebBundleBudgets {
  coldBoot: {
    maxRawJsBytes: number;
    maxGzipJsBytes: number;
    forbiddenBootPatterns: Record<string, string>;
    forbiddenProdBundlePatterns: Record<string, string>;
    studyHome: {
      maxIncJsBytes: number;
      maxIncCssBytes: number;
      eagerComponents: string[];
      deferredBranchesAndOverlays: string[];
    };
    ctms: {
      maxIncJsBytes: number;
      tabPanelModules: string[];
    };
    documentManager: {
      maxIncJsBytes: number;
      deferredOverlays: string[];
    };
    rtsmSupply: {
      deferredOverlays: string[];
    };
  };
  perChunk: {
    liveRouteViews: Record<string, ByteBudgetEntry>;
    studyCanvasOverlays: Record<string, ByteBudgetEntry>;
    productionChunkRawBytes: {
      defaultVendorOrFacadeBytes: number;
      defaultNonFacadeBytes: number;
      includesOverrides: Record<string, ByteBudgetEntry>;
    };
    productionNodeModulesBytes: {
      defaultMaxBytes: number;
      includesOverrides: Record<string, ByteBudgetEntry>;
      regexOverrides: Record<string, ByteBudgetEntry>;
    };
    demoChunkRawBytes: ByteBudgetEntry;
    demoNodeModulesBytes: {
      defaultMaxBytes: number;
      facadeEndsWithOverrides: Record<string, ByteBudgetEntry>;
      includesOverrides: Record<string, ByteBudgetEntry>;
      regexOverrides: Record<string, ByteBudgetEntry>;
    };
  };
  aggregate: {
    production: {
      maxTotalRawBytes: number;
      maxTotalLazyRawBytes: number;
      maxTotalNodeModulesBytes: number;
    };
    demo: {
      maxTotalRawBytes: number;
      maxTotalNodeModulesBytes: number;
    };
  };
}

const BUNDLE_BUDGETS: WebBundleBudgets = JSON.parse(
  fs.readFileSync(path.resolve(WEB_ROOT, "bundle-budgets.json"), "utf8")
);

function compilePatternEntries(
  entries: Record<string, string>
): ReadonlyArray<{ label: string; pattern: RegExp }> {
  return Object.entries(entries).map(([label, source]) => ({
    label,
    pattern: new RegExp(source),
  }));
}

function resolveChunkNodeModulesCap(
  fileName: string,
  facade: string,
  config: {
    defaultMaxBytes: number;
    facadeEndsWithOverrides?: Record<string, ByteBudgetEntry>;
    includesOverrides: Record<string, ByteBudgetEntry>;
    regexOverrides: Record<string, ByteBudgetEntry>;
  }
): number {
  if (config.facadeEndsWithOverrides) {
    for (const [suffix, cap] of Object.entries(
      config.facadeEndsWithOverrides
    )) {
      if (facade.endsWith(suffix)) {
        return cap.maxBytes;
      }
    }
  }
  for (const [needle, cap] of Object.entries(config.includesOverrides)) {
    if (fileName.includes(needle)) {
      return cap.maxBytes;
    }
  }
  for (const [pattern, cap] of Object.entries(config.regexOverrides)) {
    if (new RegExp(pattern).test(fileName)) {
      return cap.maxBytes;
    }
  }
  return config.defaultMaxBytes;
}

interface BundleSnapshot {
  htmlSource: string;
  chunksByFile: Map<string, Rollup.OutputChunk>;
  assetsByFile: Map<string, Rollup.OutputAsset>;
  bootChunkFiles: Set<string>;
  bootCssFiles: Set<string>;
}

function getChunkImportedCss(
  chunk: Rollup.OutputChunk
): ReadonlySet<string> | undefined {
  return (
    chunk as Rollup.OutputChunk & {
      viteMetadata?: { importedCss?: ReadonlySet<string> };
    }
  ).viteMetadata?.importedCss;
}

function extractInitialJsAssetsFromHtml(
  html: string,
  knownChunkNames: ReadonlySet<string>
): string[] {
  const assetRefs = new Set<string>();
  const scriptRe = /<script\b[^>]*\bsrc=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadRe =
    /<link\b[^>]*\brel=["']modulepreload["'][^>]*\bhref=["']([^"']+\.js)["'][^>]*>/gi;
  const preloadHrefFirstRe =
    /<link\b[^>]*\bhref=["']([^"']+\.js)["'][^>]*\brel=["']modulepreload["'][^>]*>/gi;

  for (const re of [scriptRe, preloadRe, preloadHrefFirstRe]) {
    let match: RegExpExecArray | null;
    while ((match = re.exec(html)) !== null) {
      const rawRef = match[1].replace(/^\.?\//, "");
      if (knownChunkNames.has(rawRef)) {
        assetRefs.add(rawRef);
        continue;
      }
      const matchedName = Array.from(knownChunkNames).find((fileName) =>
        rawRef.endsWith(`/${fileName}`)
      );
      assetRefs.add(matchedName || rawRef);
    }
  }
  return Array.from(assetRefs);
}

function collectStaticClosure(
  seedFiles: ReadonlyArray<string>,
  chunksByFile: ReadonlyMap<string, Rollup.OutputChunk>
): { jsFiles: Set<string>; cssFiles: Set<string>; moduleIds: string[] } {
  const jsFiles = new Set<string>(seedFiles);
  const queue = [...seedFiles];
  while (queue.length > 0) {
    const current = queue.shift()!;
    const chunk = chunksByFile.get(current);
    expect(chunk, `Expected output chunk for ${current}`).toBeDefined();
    for (const imported of chunk!.imports) {
      if (imported.endsWith(".js") && !jsFiles.has(imported)) {
        jsFiles.add(imported);
        queue.push(imported);
      }
    }
  }

  const cssFiles = new Set<string>();
  const moduleIds: string[] = [];
  for (const fileName of jsFiles) {
    const chunk = chunksByFile.get(fileName)!;
    const importedCss = getChunkImportedCss(chunk);
    if (importedCss) {
      for (const cssFile of importedCss) {
        cssFiles.add(cssFile);
      }
    }
    for (const moduleId of Object.keys(chunk.modules)) {
      moduleIds.push(moduleId.replace(/\\/g, "/"));
    }
  }
  return { jsFiles, cssFiles, moduleIds };
}

function measureJsBytes(
  fileNames: Iterable<string>,
  chunksByFile: ReadonlyMap<string, Rollup.OutputChunk>
): { rawBytes: number; gzipBytes: number } {
  let rawBytes = 0;
  let gzipBytes = 0;
  for (const fileName of fileNames) {
    const chunk = chunksByFile.get(fileName)!;
    const codeBuffer = Buffer.from(chunk.code, "utf8");
    rawBytes += codeBuffer.byteLength;
    gzipBytes += zlib.gzipSync(codeBuffer).byteLength;
  }
  return { rawBytes, gzipBytes };
}

function measureCssBytes(
  fileNames: Iterable<string>,
  assetsByFile: ReadonlyMap<string, Rollup.OutputAsset>
): number {
  let rawBytes = 0;
  for (const fileName of fileNames) {
    const asset = assetsByFile.get(fileName);
    expect(asset, `Expected CSS output asset for ${fileName}`).toBeDefined();
    const buf =
      typeof asset!.source === "string"
        ? Buffer.from(asset!.source, "utf8")
        : Buffer.from(asset!.source);
    rawBytes += buf.byteLength;
  }
  return rawBytes;
}

function findEntryChunkBySuffix(
  suffix: string,
  chunksByFile: ReadonlyMap<string, Rollup.OutputChunk>
): string {
  for (const [fileName, chunk] of chunksByFile.entries()) {
    if (
      chunk.facadeModuleId &&
      chunk.facadeModuleId.replace(/\\/g, "/").endsWith(suffix)
    ) {
      return fileName;
    }
  }
  for (const [fileName, chunk] of chunksByFile.entries()) {
    const hasModule = Object.keys(chunk.modules).some((modId) =>
      modId.replace(/\\/g, "/").split("?", 1)[0].endsWith(suffix)
    );
    if (hasModule) return fileName;
  }
  throw new Error(`Unable to locate output chunk for ${suffix}`);
}

function assertZeroMatchingModules(
  closureLabel: string,
  moduleIds: ReadonlyArray<string>,
  forbiddenSuffixes: ReadonlyArray<string>
): void {
  for (const suffix of forbiddenSuffixes) {
    const offending = moduleIds.filter((id) =>
      id.split("?", 1)[0].endsWith(suffix)
    );
    expect(
      offending,
      `${closureLabel} static closure must contain 0 B of ${suffix}, found in: ${offending.join(", ")}`
    ).toEqual([]);
  }
}

function measureChunkNodeModulesBytes(chunk: Rollup.OutputChunk): number {
  let bytes = 0;
  for (const [moduleId, info] of Object.entries(chunk.modules)) {
    if (moduleId.replace(/\\/g, "/").includes("/node_modules/")) {
      bytes += info.renderedLength ?? 0;
    }
  }
  return bytes;
}

async function buildBundleSnapshot(
  mode: "production" | "demo"
): Promise<BundleSnapshot> {
  const previousNodeEnv = process.env.NODE_ENV;
  const previousDemoMode = process.env.VITE_DEMO_MODE;
  process.env.NODE_ENV = "production";
  if (mode === "demo") {
    process.env.VITE_DEMO_MODE = "true";
  } else {
    delete process.env.VITE_DEMO_MODE;
  }

  let result: Awaited<ReturnType<typeof build>>;
  try {
    result = await build({
      root: WEB_ROOT,
      configFile: VITE_CONFIG_PATH,
      mode,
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

  const chunksByFile = new Map<string, Rollup.OutputChunk>();
  const assetsByFile = new Map<string, Rollup.OutputAsset>();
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
    typeof htmlAsset!.source === "string"
      ? htmlAsset!.source
      : Buffer.from(htmlAsset!.source).toString("utf8");

  const initialJsFiles = extractInitialJsAssetsFromHtml(
    htmlSource,
    new Set(chunksByFile.keys())
  );
  expect(initialJsFiles.length).toBeGreaterThan(0);

  const bootClosure = collectStaticClosure(initialJsFiles, chunksByFile);
  return {
    htmlSource,
    chunksByFile,
    assetsByFile,
    bootChunkFiles: bootClosure.jsFiles,
    bootCssFiles: bootClosure.cssFiles,
  };
}

describe("apps/web cold-boot bundle budget & chunk isolation", () => {
  let snapshot: BundleSnapshot;
  let demoSnapshot: BundleSnapshot;

  beforeAll(async () => {
    snapshot = await buildBundleSnapshot("production");
    demoSnapshot = await buildBundleSnapshot("demo");
  }, 60_000);

  it("keeps index.html initial JS within budget and excludes authoring, USDM/zod, and route-only API modules", () => {
    const { chunksByFile, bootChunkFiles } = snapshot;
    const bootClosure = collectStaticClosure(
      Array.from(bootChunkFiles),
      chunksByFile
    );
    const { rawBytes, gzipBytes } = measureJsBytes(
      bootClosure.jsFiles,
      chunksByFile
    );

    expect(rawBytes).toBeLessThanOrEqual(BUNDLE_BUDGETS.coldBoot.maxRawJsBytes);
    expect(gzipBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.coldBoot.maxGzipJsBytes
    );

    for (const { label, pattern } of compilePatternEntries(
      BUNDLE_BUDGETS.coldBoot.forbiddenBootPatterns
    )) {
      const offending = bootClosure.moduleIds.filter((id) => pattern.test(id));
      expect(
        offending,
        `Cold-boot chunks must contain 0 B of ${label}, found in: ${offending.join(", ")}`
      ).toEqual([]);
    }

    // Verify preserved vendor splits, lazy auth chunk, and zero unreachable third-party vendor chunks in non-demo production builds.
    const allChunkNames = Array.from(chunksByFile.keys());
    expect(allChunkNames.some((f) => f.includes("vendor-vue"))).toBe(true);
    const vendorAuthChunks = allChunkNames.filter((f) =>
      f.includes("vendor-auth")
    );
    expect(vendorAuthChunks.length).toBeGreaterThan(0);
    for (const vendorAuthChunk of vendorAuthChunks) {
      expect(bootChunkFiles.has(vendorAuthChunk)).toBe(false);
    }
    expect(allChunkNames.some((f) => f.includes("vendor-media"))).toBe(false);
    // vendor-vuedraggable is lazy-only (loaded by MdrView / ICFBuilderView) and must never enter cold boot.
    for (const dragChunk of allChunkNames.filter((f) =>
      f.includes("vendor-vuedraggable")
    )) {
      expect(bootChunkFiles.has(dragChunk)).toBe(false);
    }

    const allBundleModuleIds = Array.from(chunksByFile.values()).flatMap(
      (chunk) => Object.keys(chunk.modules).map((m) => m.replace(/\\/g, "/"))
    );
    for (const { label, pattern } of compilePatternEntries(
      BUNDLE_BUDGETS.coldBoot.forbiddenProdBundlePatterns
    )) {
      const offending = allBundleModuleIds.filter((id) => pattern.test(id));
      expect(
        offending,
        `Non-demo production bundle must contain 0 B of ${label}, found in: ${offending.join(", ")}`
      ).toEqual([]);
    }
  });

  it("enforces static closure budgets and async branch/overlay splits for StudyCanvasView, CtmsView, and DocumentManagerView", () => {
    const { chunksByFile, assetsByFile, bootChunkFiles, bootCssFiles } =
      snapshot;

    const incrementalMetrics = (entrySuffixes: ReadonlyArray<string>) => {
      const entryFiles = entrySuffixes.map((suffix) =>
        findEntryChunkBySuffix(suffix, chunksByFile)
      );
      const closure = collectStaticClosure(entryFiles, chunksByFile);
      const incJsFiles = Array.from(closure.jsFiles).filter(
        (f) => !bootChunkFiles.has(f)
      );
      const incCssFiles = Array.from(closure.cssFiles).filter(
        (f) => !bootCssFiles.has(f)
      );
      const { rawBytes: incJsBytes } = measureJsBytes(incJsFiles, chunksByFile);
      const incCssBytes = measureCssBytes(incCssFiles, assetsByFile);
      return { closure, incJsBytes, incCssBytes };
    };

    // 1. Study Home (StudyCanvasView)
    const studyHomeBudget = BUNDLE_BUDGETS.coldBoot.studyHome;
    const studyHome = incrementalMetrics(["src/views/StudyCanvasView.vue"]);
    expect(studyHome.incJsBytes).toBeLessThanOrEqual(
      studyHomeBudget.maxIncJsBytes
    );
    expect(studyHome.incCssBytes).toBeLessThanOrEqual(
      studyHomeBudget.maxIncCssBytes
    );

    for (const eagerSuffix of studyHomeBudget.eagerComponents) {
      expect(
        studyHome.closure.moduleIds.some((id) =>
          id.split("?", 1)[0].endsWith(eagerSuffix)
        ),
        `StudyCanvasView static closure should retain eager Study Home component ${eagerSuffix}`
      ).toBe(true);
    }
    assertZeroMatchingModules(
      "StudyCanvasView",
      studyHome.closure.moduleIds,
      studyHomeBudget.deferredBranchesAndOverlays
    );

    // 2. CTMS & Site Startup (CtmsView / CtmsLiveWorkspace)
    const ctmsBudget = BUNDLE_BUDGETS.coldBoot.ctms;
    const ctmsShell = incrementalMetrics(["src/views/CtmsView.vue"]);
    expect(ctmsShell.incJsBytes).toBeLessThanOrEqual(ctmsBudget.maxIncJsBytes);
    assertZeroMatchingModules(
      "CtmsView",
      ctmsShell.closure.moduleIds,
      ctmsBudget.tabPanelModules
    );

    const ctmsEntryWithActivation = incrementalMetrics([
      "src/views/CtmsView.vue",
      "src/components/clinical/SiteActivationPanel.vue",
    ]);
    expect(ctmsEntryWithActivation.incJsBytes).toBeLessThanOrEqual(
      ctmsBudget.maxIncJsBytes
    );
    assertZeroMatchingModules(
      "/ctms initial entry",
      ctmsEntryWithActivation.closure.moduleIds,
      ctmsBudget.tabPanelModules.filter(
        (m) => !m.endsWith("SiteActivationPanel.vue")
      )
    );

    const ssuEntryWithGreenlight = incrementalMetrics([
      "src/views/CtmsView.vue",
      "src/components/clinical/CtmsGreenlightSection.vue",
    ]);
    expect(ssuEntryWithGreenlight.incJsBytes).toBeLessThanOrEqual(
      ctmsBudget.maxIncJsBytes
    );
    assertZeroMatchingModules(
      "/ssu initial entry",
      ssuEntryWithGreenlight.closure.moduleIds,
      ctmsBudget.tabPanelModules.filter(
        (m) => !m.endsWith("CtmsGreenlightSection.vue")
      )
    );

    // 3. Embedded eTMF (DocumentManagerView) & RTSM Supply (RtsmSupplySection)
    const docManagerBudget = BUNDLE_BUDGETS.coldBoot.documentManager;
    const etmfHub = incrementalMetrics(["src/views/DocumentManagerView.vue"]);
    expect(etmfHub.incJsBytes).toBeLessThanOrEqual(
      docManagerBudget.maxIncJsBytes
    );
    assertZeroMatchingModules(
      "DocumentManagerView",
      etmfHub.closure.moduleIds,
      docManagerBudget.deferredOverlays
    );

    const rtsmSupply = incrementalMetrics([
      "src/components/clinical/RtsmSupplySection.vue",
    ]);
    assertZeroMatchingModules(
      "RtsmSupplySection",
      rtsmSupply.closure.moduleIds,
      BUNDLE_BUDGETS.coldBoot.rtsmSupply.deferredOverlays
    );
  });

  it("enforces route closure budgets across all live views and all 22 lazy StudyCanvasView overlays", () => {
    const { chunksByFile, bootChunkFiles } = snapshot;

    // Confirm zero live src/views/*.vue modules in the production bundle escape LIVE_ROUTE_VIEW_INCREMENTAL_BUDGETS
    // (CtmsLiveWorkspace.vue is co-bundled inside CtmsView.vue).
    const bundledViewSuffixes = new Set<string>();
    for (const chunk of chunksByFile.values()) {
      for (const moduleId of Object.keys(chunk.modules)) {
        const clean = moduleId.replace(/\\/g, "/").split("?", 1)[0];
        const viewIdx = clean.indexOf("src/views/");
        if (viewIdx >= 0 && clean.endsWith(".vue")) {
          const suffix = clean.slice(viewIdx);
          if (
            suffix !== "src/views/CtmsLiveWorkspace.vue" &&
            suffix !== "src/views/EcrfLiveWorkspace.vue"
          ) {
            bundledViewSuffixes.add(suffix);
          }
        }
      }
    }

    const liveRouteViewEntries = Object.entries(
      BUNDLE_BUDGETS.perChunk.liveRouteViews
    );
    const budgetedViewSuffixes = new Set(
      liveRouteViewEntries.map(([suffix]) => suffix)
    );
    expect(Array.from(bundledViewSuffixes).sort()).toEqual(
      Array.from(budgetedViewSuffixes).sort()
    );

    for (const [suffix, { maxBytes: maxIncJsBytes }] of liveRouteViewEntries) {
      const entryFile = findEntryChunkBySuffix(suffix, chunksByFile);
      const closure = collectStaticClosure([entryFile], chunksByFile);
      const incJsFiles = Array.from(closure.jsFiles).filter(
        (fileName) => !bootChunkFiles.has(fileName)
      );
      const { rawBytes } = measureJsBytes(incJsFiles, chunksByFile);
      expect(
        rawBytes,
        `${suffix} incremental closure (${rawBytes} B) exceeded ${maxIncJsBytes} B`
      ).toBeLessThanOrEqual(maxIncJsBytes);
    }

    const overlayEntries = Object.entries(
      BUNDLE_BUDGETS.perChunk.studyCanvasOverlays
    );
    expect(overlayEntries).toHaveLength(22);
    const studyCanvasEntry = findEntryChunkBySuffix(
      "src/views/StudyCanvasView.vue",
      chunksByFile
    );
    const studyBaseClosure = collectStaticClosure(
      [...bootChunkFiles, studyCanvasEntry],
      chunksByFile
    );

    for (const [
      suffix,
      { maxBytes: maxIncOverCanvasBytes },
    ] of overlayEntries) {
      const overlayEntry = findEntryChunkBySuffix(suffix, chunksByFile);
      const overlayClosure = collectStaticClosure([overlayEntry], chunksByFile);
      const incFiles = Array.from(overlayClosure.jsFiles).filter(
        (fileName) => !studyBaseClosure.jsFiles.has(fileName)
      );
      const { rawBytes } = measureJsBytes(incFiles, chunksByFile);
      expect(
        rawBytes,
        `${suffix} incremental closure over StudyCanvasView (${rawBytes} B) exceeded ${maxIncOverCanvasBytes} B`
      ).toBeLessThanOrEqual(maxIncOverCanvasBytes);
    }
  });

  it("enforces per-chunk byte caps, aggregate bundle caps, and node_modules byte limits across all production and demo chunks", () => {
    const { chunksByFile, bootChunkFiles } = snapshot;

    // 1. Non-demo production: zero virtual demo-view stub chunks, strict per-chunk raw caps across 100% of chunks,
    //    and strict per-chunk + aggregate node_modules byte limits.
    let totalProdRawBytes = 0;
    let totalProdLazyRawBytes = 0;
    let totalProdNodeModulesBytes = 0;

    for (const [fileName, chunk] of chunksByFile.entries()) {
      expect(
        fileName.includes("demo-view-prod-stub"),
        `Unreachable demo route stub chunk emitted in production build: ${fileName}`
      ).toBe(false);

      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalProdRawBytes += rawBytes;
      if (!bootChunkFiles.has(fileName)) {
        totalProdLazyRawBytes += rawBytes;
      }

      const prodChunkCaps = BUNDLE_BUDGETS.perChunk.productionChunkRawBytes;
      const isVendorOrFacade =
        Boolean(chunk.facadeModuleId) || fileName.includes("vendor-");
      let maxChunkRawBytes = isVendorOrFacade
        ? prodChunkCaps.defaultVendorOrFacadeBytes
        : prodChunkCaps.defaultNonFacadeBytes;
      for (const [needle, cap] of Object.entries(
        prodChunkCaps.includesOverrides
      )) {
        if (fileName.includes(needle)) {
          maxChunkRawBytes = cap.maxBytes;
          break;
        }
      }
      expect(
        rawBytes,
        `Production chunk ${fileName} (${rawBytes} B) exceeded per-chunk cap (${maxChunkRawBytes} B)`
      ).toBeLessThanOrEqual(maxChunkRawBytes);

      const nodeModulesBytes = measureChunkNodeModulesBytes(chunk);
      totalProdNodeModulesBytes += nodeModulesBytes;

      const maxChunkNodeModulesBytes = resolveChunkNodeModulesCap(
        fileName,
        chunk.facadeModuleId?.replace(/\\/g, "/") ?? "",
        BUNDLE_BUDGETS.perChunk.productionNodeModulesBytes
      );

      expect(
        nodeModulesBytes,
        `Production chunk ${fileName} node_modules payload (${nodeModulesBytes} B) exceeded cap (${maxChunkNodeModulesBytes} B)`
      ).toBeLessThanOrEqual(maxChunkNodeModulesBytes);
    }

    expect(totalProdRawBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.aggregate.production.maxTotalRawBytes
    );
    expect(totalProdLazyRawBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.aggregate.production.maxTotalLazyRawBytes
    );
    expect(totalProdNodeModulesBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.aggregate.production.maxTotalNodeModulesBytes
    );

    // 2. Demo build: 100% of demo chunks stay within per-chunk raw and node_modules byte limits.
    let totalDemoRawBytes = 0;
    let totalDemoNodeModulesBytes = 0;
    const maxDemoChunkRawBytes =
      BUNDLE_BUDGETS.perChunk.demoChunkRawBytes.maxBytes;
    for (const [fileName, chunk] of demoSnapshot.chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalDemoRawBytes += rawBytes;
      expect(
        rawBytes,
        `Demo chunk ${fileName} (${rawBytes} B) exceeded ${maxDemoChunkRawBytes} B per-chunk cap`
      ).toBeLessThanOrEqual(maxDemoChunkRawBytes);

      const nodeModulesBytes = measureChunkNodeModulesBytes(chunk);
      totalDemoNodeModulesBytes += nodeModulesBytes;
      const facade = chunk.facadeModuleId?.replace(/\\/g, "/") ?? "";

      const maxDemoNodeModulesBytes = resolveChunkNodeModulesCap(
        fileName,
        facade,
        BUNDLE_BUDGETS.perChunk.demoNodeModulesBytes
      );

      expect(
        nodeModulesBytes,
        `Demo chunk ${fileName} node_modules payload (${nodeModulesBytes} B) exceeded cap (${maxDemoNodeModulesBytes} B)`
      ).toBeLessThanOrEqual(maxDemoNodeModulesBytes);
    }

    expect(totalDemoRawBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.aggregate.demo.maxTotalRawBytes
    );
    expect(totalDemoNodeModulesBytes).toBeLessThanOrEqual(
      BUNDLE_BUDGETS.aggregate.demo.maxTotalNodeModulesBytes
    );
  });
});
