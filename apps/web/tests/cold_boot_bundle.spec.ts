import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";
import { build, type Rollup } from "vite";
import { beforeAll, describe, expect, it } from "vitest";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const WEB_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(WEB_ROOT, "vite.config.js");

const FORBIDDEN_BOOT_PATTERNS: ReadonlyArray<{
  label: string;
  pattern: RegExp;
}> = [
  { label: "vuedraggable", pattern: /(?:^|\/)vuedraggable(?:\/|$)/ },
  { label: "sortablejs", pattern: /(?:^|\/)sortablejs(?:\/|$)/ },
  {
    label: "packages/usdm-schemas",
    pattern: /packages\/usdm-schemas\//,
  },
  { label: "zod", pattern: /node_modules\/zod\// },
  { label: "stores/clinical.ts", pattern: /src\/stores\/clinical\.ts$/ },
  { label: "api/ctmsApi.ts", pattern: /src\/api\/ctmsApi\.ts$/ },
  { label: "api/etmf.ts", pattern: /src\/api\/etmf\.ts$/ },
  { label: "api/training.ts", pattern: /src\/api\/training\.ts$/ },
  { label: "api/soaClient.ts", pattern: /src\/api\/soaClient\.ts$/ },
  {
    label: "api/ingestionClient.ts",
    pattern: /src\/api\/ingestionClient\.ts$/,
  },
  { label: "api/designer.ts", pattern: /src\/api\/designer\.ts$/ },
  { label: "api/auditor.ts", pattern: /src\/api\/auditor\.ts$/ },
  { label: "api/econsent.ts", pattern: /src\/api\/econsent\.ts$/ },
  { label: "api/fileshare.ts", pattern: /src\/api\/fileshare\.ts$/ },
  {
    label: "api/terminologyClient.ts",
    pattern: /src\/api\/terminologyClient\.ts$/,
  },
  {
    label: "api/observationValue.ts",
    pattern: /src\/api\/observationValue\.ts$/,
  },
  { label: "api/ecrfFormsApi.ts", pattern: /src\/api\/ecrfFormsApi\.ts$/ },
  {
    label: "api/ecrfQueriesApi.ts",
    pattern: /src\/api\/ecrfQueriesApi\.ts$/,
  },
  { label: "api/interop.ts", pattern: /src\/api\/interop\.ts$/ },
  {
    label: "api/statisticalComputing.ts",
    pattern: /src\/api\/statisticalComputing\.ts$/,
  },
  {
    label: "api/kernelGovernanceApi.ts",
    pattern: /src\/api\/kernelGovernanceApi\.ts$/,
  },
  {
    label: "canvas/ecrfRedirect.ts",
    pattern: /src\/canvas\/ecrfRedirect\.ts$/,
  },
  { label: "vue-i18n", pattern: /(?:^|\/)vue-i18n(?:\/|$)/ },
  { label: "@intlify", pattern: /(?:^|\/)@intlify(?:\/|$)/ },
  { label: "src/locales/", pattern: /src\/locales\// },
  { label: "ContextualHelpDrawer", pattern: /ContextualHelpDrawer/ },
  { label: "TicketCreateModal", pattern: /TicketCreateModal/ },
  { label: "CanvasPalette", pattern: /CanvasPalette/ },
  { label: "studyCanvas", pattern: /studyCanvas/ },
  { label: "kernelApi", pattern: /src\/api\/kernelApi\.ts$/ },
  { label: "keycloak-js", pattern: /(?:^|\/)keycloak-js(?:\/|$)/ },
];

const STUDY_HOME_EAGER_COMPONENTS: ReadonlyArray<string> = [
  "src/components/canvas/StudyPulse.vue",
  "src/components/canvas/StudySitesPanel.vue",
  "src/components/ai/NeedsAttention.vue",
  "src/components/canvas/WorkQueuesPanel.vue",
  "src/components/canvas/StudyActivity.vue",
  "src/components/canvas/CanvasInspector.vue",
];

const STUDY_CANVAS_DEFERRED_BRANCHES_AND_OVERLAYS: ReadonlyArray<string> = [
  "src/components/ai/ProposalReview.vue",
  "src/views/ObservationView.vue",
  "src/components/canvas/CanvasFormWorkspace.vue",
  "src/components/canvas/ParticipantRecord.vue",
  "src/components/canvas/ParticipantsSection.vue",
  "src/components/canvas/SitesSection.vue",
  "src/components/canvas/ProtocolVersionsSection.vue",
  "src/components/canvas/ScheduleOfActivitiesSection.vue",
  "src/components/clinical/SiteActivationPanel.vue",
  "src/components/clinical/CtmsGreenlightSection.vue",
  "src/components/clinical/CtmsMilestonesSection.vue",
  "src/components/clinical/CtmsDelegationSection.vue",
  "src/components/clinical/CtmsMonitoringSection.vue",
  "src/components/clinical/RtsmSupplySection.vue",
  "src/views/DocumentManagerView.vue",
  "src/views/StudyTrainingView.vue",
  "src/components/canvas/QueriesSection.vue",
  "src/components/canvas/LocksSection.vue",
  "src/components/canvas/ValidationSection.vue",
  "src/components/canvas/ExportsSection.vue",
  "src/components/canvas/CanvasPalette.vue",
  "SignOutConfirmModal.vue",
  "SignatureCaptureModal.vue",
];

const CTMS_TAB_PANEL_MODULES: ReadonlyArray<string> = [
  "src/components/clinical/SiteActivationPanel.vue",
  "src/components/clinical/CtmsGreenlightSection.vue",
  "src/components/clinical/CtmsMilestonesSection.vue",
  "src/components/clinical/CtmsMonitoringSection.vue",
  "src/components/clinical/CtmsDelegationSection.vue",
  "src/components/clinical/RtsmSupplySection.vue",
];

const DOCUMENT_MANAGER_DEFERRED_OVERLAYS: ReadonlyArray<string> = [
  "src/components/etmf/CraQcQueue.vue",
  "src/components/etmf/PdfPreviewModal.vue",
  "src/components/etmf/ExportJobDrawer.vue",
  "src/components/etmf/BatchUploadDrawer.vue",
];

const LIVE_ROUTE_VIEW_INCREMENTAL_BUDGETS: ReadonlyArray<{
  suffix: string;
  maxIncJsBytes: number;
}> = [
  { suffix: "src/views/OverviewView.vue", maxIncJsBytes: 125 * 1024 },
  { suffix: "src/views/PlansView.vue", maxIncJsBytes: 45 * 1024 },
  { suffix: "src/views/TrialSetupView.vue", maxIncJsBytes: 30 * 1024 },
  { suffix: "src/views/LoginView.vue", maxIncJsBytes: 20 * 1024 },
  { suffix: "src/views/ForbiddenView.vue", maxIncJsBytes: 16 * 1024 },
  { suffix: "src/views/UnavailableView.vue", maxIncJsBytes: 35 * 1024 },
  { suffix: "src/views/StudyCanvasView.vue", maxIncJsBytes: 315_000 },
  { suffix: "src/views/CtmsView.vue", maxIncJsBytes: 195_000 },
  { suffix: "src/views/DocumentManagerView.vue", maxIncJsBytes: 246_000 },
  { suffix: "src/views/ObservationView.vue", maxIncJsBytes: 270 * 1024 },
  { suffix: "src/views/TicketsView.vue", maxIncJsBytes: 290 * 1024 },
  { suffix: "src/views/KnowledgeView.vue", maxIncJsBytes: 220 * 1024 },
  { suffix: "src/views/StudyTrainingView.vue", maxIncJsBytes: 190 * 1024 },
  // 2+8 product views promoted to live AVAILABLE_SCREENS (#6458, #6484)
  { suffix: "src/views/AuditView.vue", maxIncJsBytes: 200 * 1024 },
  { suffix: "src/views/AuditorView.vue", maxIncJsBytes: 85 * 1024 },
  { suffix: "src/views/ConsentAuthoringView.vue", maxIncJsBytes: 80 * 1024 },
  { suffix: "src/views/EcrfView.vue", maxIncJsBytes: 440 * 1024 },
  { suffix: "src/views/ICFBuilderView.vue", maxIncJsBytes: 210 * 1024 },
  { suffix: "src/views/LaySummaryPortal.vue", maxIncJsBytes: 50 * 1024 },
  { suffix: "src/views/MdrView.vue", maxIncJsBytes: 350 * 1024 },
  { suffix: "src/views/MedicalCodingView.vue", maxIncJsBytes: 150 * 1024 },
  { suffix: "src/views/NotificationsView.vue", maxIncJsBytes: 35 * 1024 },
  {
    suffix: "src/views/ProtocolDigitizationView.vue",
    maxIncJsBytes: 165 * 1024,
  },
  { suffix: "src/views/QualityCockpitView.vue", maxIncJsBytes: 260 * 1024 },
  { suffix: "src/views/RulesView.vue", maxIncJsBytes: 135 * 1024 },
  { suffix: "src/views/TelehealthDtpView.vue", maxIncJsBytes: 150 * 1024 },
];

const STUDY_CANVAS_OVERLAY_INCREMENTAL_BUDGETS: ReadonlyArray<{
  suffix: string;
  maxIncOverCanvasBytes: number;
}> = [
  {
    suffix: "src/components/canvas/CanvasFormWorkspace.vue",
    maxIncOverCanvasBytes: 285 * 1024,
  },
  {
    suffix: "src/components/canvas/CanvasPalette.vue",
    maxIncOverCanvasBytes: 34 * 1024,
  },
  {
    suffix: "src/components/shell/LazySignOutConfirmModal.js",
    maxIncOverCanvasBytes: 16 * 1024,
  },
  {
    suffix: "src/components/canvas/ExportsSection.vue",
    maxIncOverCanvasBytes: 20 * 1024,
  },
  {
    suffix: "src/components/canvas/LocksSection.vue",
    maxIncOverCanvasBytes: 165 * 1024,
  },
  {
    suffix: "src/components/canvas/ValidationSection.vue",
    maxIncOverCanvasBytes: 68 * 1024,
  },
  {
    suffix: "src/components/canvas/ParticipantRecord.vue",
    maxIncOverCanvasBytes: 170 * 1024,
  },
  {
    suffix: "src/components/canvas/ParticipantsSection.vue",
    maxIncOverCanvasBytes: 75 * 1024,
  },
  {
    suffix: "src/components/canvas/ProtocolVersionsSection.vue",
    maxIncOverCanvasBytes: 155 * 1024,
  },
  {
    suffix: "src/components/canvas/ScheduleOfActivitiesSection.vue",
    maxIncOverCanvasBytes: 32 * 1024,
  },
  {
    suffix: "src/components/canvas/SitesSection.vue",
    maxIncOverCanvasBytes: 72 * 1024,
  },
  {
    suffix: "src/components/canvas/QueriesSection.vue",
    maxIncOverCanvasBytes: 92 * 1024,
  },
  {
    suffix: "src/components/clinical/SiteActivationPanel.vue",
    maxIncOverCanvasBytes: 72 * 1024,
  },
  {
    suffix: "src/components/clinical/CtmsGreenlightSection.vue",
    maxIncOverCanvasBytes: 85 * 1024,
  },
  {
    suffix: "src/components/clinical/CtmsMilestonesSection.vue",
    maxIncOverCanvasBytes: 85 * 1024,
  },
  {
    suffix: "src/components/clinical/CtmsDelegationSection.vue",
    maxIncOverCanvasBytes: 85 * 1024,
  },
  {
    suffix: "src/components/clinical/CtmsMonitoringSection.vue",
    maxIncOverCanvasBytes: 100 * 1024,
  },
  {
    suffix: "src/components/clinical/RtsmSupplySection.vue",
    maxIncOverCanvasBytes: 92 * 1024,
  },
  {
    suffix: "src/components/ai/ProposalReview.vue",
    maxIncOverCanvasBytes: 24 * 1024,
  },
  {
    suffix: "src/views/DocumentManagerView.vue",
    maxIncOverCanvasBytes: 155 * 1024,
  },
  {
    suffix: "src/views/ObservationView.vue",
    maxIncOverCanvasBytes: 165 * 1024,
  },
  {
    suffix: "src/views/StudyTrainingView.vue",
    maxIncOverCanvasBytes: 80 * 1024,
  },
];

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

    // Cold-boot budget after deferring i18n, closed overlays, canvas/onboarding stores, and kernelApi barrel,
    // plus unified 2+8 workspace routing tables (#6458, #6484): <= 290 kB raw JS and <= 105 kB gzip JS.
    expect(rawBytes).toBeLessThanOrEqual(Math.floor(290 * 1024));
    expect(gzipBytes).toBeLessThanOrEqual(Math.floor(105 * 1024));

    for (const { label, pattern } of FORBIDDEN_BOOT_PATTERNS) {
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
    const forbiddenProdBundlePatterns: ReadonlyArray<{
      label: string;
      pattern: RegExp;
    }> = [{ label: "hls.js", pattern: /(?:^|\/)hls\.js(?:\/|$)/ }];
    for (const { label, pattern } of forbiddenProdBundlePatterns) {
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

    // 1. Study Home (StudyCanvasView): <= 315 kB incremental JS, <= 45 kB incremental CSS,
    //    6 Study Home/layout components eager, and 0 B of the 19 inactive branches or standalone overlays.
    const studyHome = incrementalMetrics(["src/views/StudyCanvasView.vue"]);
    expect(studyHome.incJsBytes).toBeLessThanOrEqual(315_000);
    expect(studyHome.incCssBytes).toBeLessThanOrEqual(45_000);

    for (const eagerSuffix of STUDY_HOME_EAGER_COMPONENTS) {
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
      STUDY_CANVAS_DEFERRED_BRANCHES_AND_OVERLAYS
    );

    // 2. CTMS & Site Startup (CtmsView / CtmsLiveWorkspace):
    //    CtmsView static closure contains 0 B of the 6 lazy tab panels, and landing on /ctms
    //    (SiteActivationPanel) or /ssu (CtmsGreenlightSection) stays <= 195 kB incremental JS.
    const ctmsShell = incrementalMetrics(["src/views/CtmsView.vue"]);
    expect(ctmsShell.incJsBytes).toBeLessThanOrEqual(195_000);
    assertZeroMatchingModules(
      "CtmsView",
      ctmsShell.closure.moduleIds,
      CTMS_TAB_PANEL_MODULES
    );

    const ctmsEntryWithActivation = incrementalMetrics([
      "src/views/CtmsView.vue",
      "src/components/clinical/SiteActivationPanel.vue",
    ]);
    expect(ctmsEntryWithActivation.incJsBytes).toBeLessThanOrEqual(195_000);
    assertZeroMatchingModules(
      "/ctms initial entry",
      ctmsEntryWithActivation.closure.moduleIds,
      CTMS_TAB_PANEL_MODULES.filter(
        (m) => !m.endsWith("SiteActivationPanel.vue")
      )
    );

    const ssuEntryWithGreenlight = incrementalMetrics([
      "src/views/CtmsView.vue",
      "src/components/clinical/CtmsGreenlightSection.vue",
    ]);
    expect(ssuEntryWithGreenlight.incJsBytes).toBeLessThanOrEqual(195_000);
    assertZeroMatchingModules(
      "/ssu initial entry",
      ssuEntryWithGreenlight.closure.moduleIds,
      CTMS_TAB_PANEL_MODULES.filter(
        (m) => !m.endsWith("CtmsGreenlightSection.vue")
      )
    );

    // 3. Embedded eTMF (DocumentManagerView) & RTSM Supply (RtsmSupplySection):
    //    DocumentManagerView stays <= 246 kB incremental JS and excludes closed drawers/modals/QC queue;
    //    RtsmSupplySection excludes closed reconciliation drawer and signature modal.
    const etmfHub = incrementalMetrics(["src/views/DocumentManagerView.vue"]);
    expect(etmfHub.incJsBytes).toBeLessThanOrEqual(246_000);
    assertZeroMatchingModules(
      "DocumentManagerView",
      etmfHub.closure.moduleIds,
      DOCUMENT_MANAGER_DEFERRED_OVERLAYS
    );

    const rtsmSupply = incrementalMetrics([
      "src/components/clinical/RtsmSupplySection.vue",
    ]);
    assertZeroMatchingModules(
      "RtsmSupplySection",
      rtsmSupply.closure.moduleIds,
      [
        "src/components/clinical/BulkIpKitReconciliationDrawer.vue",
        "SignatureCaptureModal.vue",
      ]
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

    const budgetedViewSuffixes = new Set(
      LIVE_ROUTE_VIEW_INCREMENTAL_BUDGETS.map((entry) => entry.suffix)
    );
    expect(Array.from(bundledViewSuffixes).sort()).toEqual(
      Array.from(budgetedViewSuffixes).sort()
    );

    for (const {
      suffix,
      maxIncJsBytes,
    } of LIVE_ROUTE_VIEW_INCREMENTAL_BUDGETS) {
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

    expect(STUDY_CANVAS_OVERLAY_INCREMENTAL_BUDGETS).toHaveLength(22);
    const studyCanvasEntry = findEntryChunkBySuffix(
      "src/views/StudyCanvasView.vue",
      chunksByFile
    );
    const studyBaseClosure = collectStaticClosure(
      [...bootChunkFiles, studyCanvasEntry],
      chunksByFile
    );

    for (const {
      suffix,
      maxIncOverCanvasBytes,
    } of STUDY_CANVAS_OVERLAY_INCREMENTAL_BUDGETS) {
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

      const isVendorOrFacade =
        Boolean(chunk.facadeModuleId) || fileName.includes("vendor-");
      let maxChunkRawBytes = isVendorOrFacade ? 160 * 1024 : 75 * 1024;
      if (fileName.includes("MdrView-")) {
        maxChunkRawBytes = 255 * 1024;
      } else if (fileName.includes("EcrfFormPanel-")) {
        maxChunkRawBytes = 105 * 1024;
      }
      expect(
        rawBytes,
        `Production chunk ${fileName} (${rawBytes} B) exceeded per-chunk cap (${maxChunkRawBytes} B)`
      ).toBeLessThanOrEqual(maxChunkRawBytes);

      const nodeModulesBytes = measureChunkNodeModulesBytes(chunk);
      totalProdNodeModulesBytes += nodeModulesBytes;

      let maxChunkNodeModulesBytes = 6 * 1024;
      if (fileName.includes("vendor-vue")) {
        maxChunkNodeModulesBytes = 290 * 1024;
      } else if (fileName.includes("vendor-auth")) {
        maxChunkNodeModulesBytes = 75 * 1024;
      } else if (fileName.includes("vendor-openapi")) {
        maxChunkNodeModulesBytes = 14 * 1024;
      } else if (fileName.includes("vendor-query")) {
        maxChunkNodeModulesBytes = 85 * 1024;
      } else if (fileName.includes("vendor-vuedraggable")) {
        maxChunkNodeModulesBytes = 90 * 1024;
      } else if (fileName.includes("MdrView-")) {
        maxChunkNodeModulesBytes = 180 * 1024;
      } else if (fileName.includes("useQuery-")) {
        maxChunkNodeModulesBytes = 12 * 1024;
      } else if (fileName.includes("EntityPeekDrawerHost")) {
        maxChunkNodeModulesBytes = 12 * 1024;
      } else if (/\/auth-[^/]+\.js$/.test(fileName)) {
        maxChunkNodeModulesBytes = 18 * 1024;
      } else if (fileName.includes("routeIcons")) {
        maxChunkNodeModulesBytes = 16 * 1024;
      } else if (/\/i18n-[^/]+\.js$/.test(fileName)) {
        maxChunkNodeModulesBytes = 150 * 1024;
      }

      expect(
        nodeModulesBytes,
        `Production chunk ${fileName} node_modules payload (${nodeModulesBytes} B) exceeded cap (${maxChunkNodeModulesBytes} B)`
      ).toBeLessThanOrEqual(maxChunkNodeModulesBytes);
    }

    expect(totalProdRawBytes).toBeLessThanOrEqual(3_300 * 1024);
    expect(totalProdLazyRawBytes).toBeLessThanOrEqual(3_050 * 1024);
    expect(totalProdNodeModulesBytes).toBeLessThanOrEqual(900 * 1024);

    // 2. Demo build: 100% of demo chunks stay within per-chunk raw and node_modules byte limits.
    let totalDemoRawBytes = 0;
    let totalDemoNodeModulesBytes = 0;
    for (const [fileName, chunk] of demoSnapshot.chunksByFile.entries()) {
      const rawBytes = Buffer.byteLength(chunk.code, "utf8");
      totalDemoRawBytes += rawBytes;
      expect(
        rawBytes,
        `Demo chunk ${fileName} (${rawBytes} B) exceeded 235 KiB per-chunk cap`
      ).toBeLessThanOrEqual(235 * 1024);

      const nodeModulesBytes = measureChunkNodeModulesBytes(chunk);
      totalDemoNodeModulesBytes += nodeModulesBytes;
      const facade = chunk.facadeModuleId?.replace(/\\/g, "/") ?? "";

      let maxDemoNodeModulesBytes = 18 * 1024;
      if (fileName.includes("vendor-vue")) {
        maxDemoNodeModulesBytes = 305 * 1024;
      } else if (facade.endsWith("src/mocks/browser.js")) {
        maxDemoNodeModulesBytes = 260 * 1024;
      } else if (facade.endsWith("packages/usdm-schemas/src/index.ts")) {
        maxDemoNodeModulesBytes = 190 * 1024;
      } else if (/\/i18n-[^/]+\.js$/.test(fileName)) {
        maxDemoNodeModulesBytes = 150 * 1024;
      } else if (fileName.includes("vendor-auth")) {
        maxDemoNodeModulesBytes = 75 * 1024;
      } else if (fileName.includes("vendor-query")) {
        maxDemoNodeModulesBytes = 85 * 1024;
      } else if (fileName.includes("vendor-vuedraggable")) {
        maxDemoNodeModulesBytes = 65 * 1024;
      }

      expect(
        nodeModulesBytes,
        `Demo chunk ${fileName} node_modules payload (${nodeModulesBytes} B) exceeded cap (${maxDemoNodeModulesBytes} B)`
      ).toBeLessThanOrEqual(maxDemoNodeModulesBytes);
    }

    expect(totalDemoRawBytes).toBeLessThanOrEqual(4_500 * 1024);
    expect(totalDemoNodeModulesBytes).toBeLessThanOrEqual(1_050 * 1024);
  });
});
