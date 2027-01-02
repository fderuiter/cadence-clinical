import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { extractHtmlTagBlocks, walkFiles } from "ui/vitest";
import { EXEMPT_2D_CLINICAL_MATRICES } from "../../../../scripts/eslint/allowlists/index.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, "../..");
const repoRoot = path.resolve(appRoot, "../..");
const webSrcDir = path.join(appRoot, "src");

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

const MIGRATED_WEB_CLINICAL_HUB_FILES = [
  "components/canvas/ParticipantsSection.vue",
  "components/canvas/SitesSection.vue",
  "components/canvas/AddParticipantForm.vue",
  "components/canvas/ProtocolVersionsSection.vue",
  "components/canvas/LocksSection.vue",
  "components/canvas/QueriesSection.vue",
  "components/clinical/CtmsGreenlightSection.vue",
  "components/clinical/CtmsMilestonesSection.vue",
  "components/clinical/CtmsMonitoringSection.vue",
  "components/clinical/CtmsDelegationSection.vue",
  "components/clinical/RtsmSupplySection.vue",
  "components/clinical/SiteActivationPanel.vue",
  "components/clinical/BulkIpKitReconciliationDrawer.vue",
  "components/etmf/CraQcQueue.vue",
  "components/etmf/BatchUploadDrawer.vue",
  "views/DocumentsHubView.vue",
  "views/DocumentManagerView.vue",
  "views/TicketsView.vue",
  "components/tickets/TicketCreateModal.vue",
  "components/tickets/TicketSignModal.vue",
  "components/tickets/TicketDetailDrawer.vue",
  "components/ecrf/EcrfItemTable.vue",
  "components/ecrf/EcrfSignaturesSection.vue",
  "views/ObservationView.vue",
  "views/AuditView.vue",
];

type AstNode = {
  type?: string;
  id?: { type?: string; name?: string } | null;
  local?: { name?: string } | null;
  callee?: {
    type?: string;
    name?: string;
    object?: { type?: string; name?: string };
    property?: { type?: string; name?: string };
  };
  loc?: { start: { line: number } } | null;
  [key: string]: unknown;
};

function extractScripts(filePath: string, raw: string): string[] {
  if (!filePath.endsWith(".vue")) return [raw];
  return extractHtmlTagBlocks(raw, "script").map((block) => block.body);
}

function collectDeclaredFunctionsAndVars(ast: AstNode): Set<string> {
  const localBindings = new Set<string>();
  function visit(node: unknown) {
    if (!node || typeof node !== "object") return;
    const n = node as AstNode;
    if (
      (n.type === "FunctionDeclaration" || n.type === "FunctionExpression") &&
      n.id?.name
    ) {
      localBindings.add(n.id.name);
    } else if (
      n.type === "VariableDeclarator" &&
      n.id?.type === "Identifier" &&
      n.id.name
    ) {
      localBindings.add(n.id.name);
    } else if (
      (n.type === "ImportSpecifier" || n.type === "ImportDefaultSpecifier") &&
      n.local?.name
    ) {
      localBindings.add(n.local.name);
    }
    for (const key of Object.keys(n)) {
      if (key === "loc" || key === "comments") continue;
      const child = n[key];
      if (Array.isArray(child)) child.forEach(visit);
      else if (child && typeof child === "object") visit(child);
    }
  }
  visit(ast);
  return localBindings;
}

describe("apps/web Design System Harmony — Overlays, Shared Primitives & Grids", () => {
  it("retains zero duplicated EmptyState.vue, use2DGrid, useFocusTrap, or useEscapeClose copies in apps/web", () => {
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

    const webVueFiles = walkFiles(webSrcDir, [".vue"]);
    const violatingFiles = webVueFiles
      .filter((file) =>
        backdropSuppressionRe.test(fs.readFileSync(file, "utf-8"))
      )
      .map((file) => path.relative(appRoot, file));
    expect(violatingFiles).toEqual([]);
  });

  it("migrates all apps/web *Drawer.vue components onto ClinicalDrawer and keeps eslint.config.mjs drawer allowlist clean", () => {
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
      "components/auditor/CheckpointVerifierDrawer.vue",
      "components/auditor/DispositionProvenanceDrawer.vue",
      "components/blueprint/BlueprintAmendmentDrawer.vue",
      "components/blueprint/BlueprintCompileDrawer.vue",
      "components/canvas/RegisterPatientDrawer.vue",
      "components/clinical/AtlasFileDocumentDrawer.vue",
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

  it("eliminates all native alert(), confirm(), and prompt() calls and no-alert suppressions across apps/web/src", async () => {
    const { parse } = await import("@babel/parser");
    const sourceFiles = walkFiles(webSrcDir, [".js", ".ts", ".vue"]);
    const suppressedFiles: string[] = [];
    const nativeDialogCalls: string[] = [];
    const dialogNames = new Set(["alert", "confirm", "prompt"]);
    const globalReceivers = new Set(["window", "globalThis", "self"]);

    for (const file of sourceFiles) {
      const raw = fs.readFileSync(file, "utf-8");
      const rel = path.relative(appRoot, file);
      if (raw.includes("no-alert")) {
        suppressedFiles.push(rel);
      }
      for (const script of extractScripts(file, raw)) {
        const ast = parse(script, {
          sourceType: "module",
          plugins: ["typescript", "jsx"],
        });
        const localBindings = collectDeclaredFunctionsAndVars(
          ast.program as unknown as AstNode
        );
        const walkAst = (node: unknown) => {
          if (!node || typeof node !== "object") return;
          const n = node as AstNode;
          if (n.type === "CallExpression") {
            const callee = n.callee;
            if (
              callee?.type === "Identifier" &&
              callee.name &&
              dialogNames.has(callee.name) &&
              !localBindings.has(callee.name)
            ) {
              nativeDialogCalls.push(
                `${rel}:${n.loc?.start.line ?? 0} (${callee.name})`
              );
            } else if (
              callee?.type === "MemberExpression" &&
              callee.object?.type === "Identifier" &&
              callee.object.name &&
              globalReceivers.has(callee.object.name) &&
              callee.property?.type === "Identifier" &&
              callee.property.name &&
              dialogNames.has(callee.property.name)
            ) {
              nativeDialogCalls.push(
                `${rel}:${n.loc?.start.line ?? 0} (${callee.object.name}.${callee.property.name})`
              );
            }
          }
          for (const key of Object.keys(n)) {
            if (key === "loc" || key === "comments") continue;
            const child = n[key];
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

  it("migrates all 4 clinician web upload dropzones onto ClinicalDropzone", () => {
    const dropzoneFiles = [
      "components/etmf/BatchUploadDrawer.vue",
      "components/etmf/DocumentGrid.vue",
      "components/SynonymImportDrawer.vue",
      "components/clinical/CellGeneTherapyCocConsole.vue",
    ];

    for (const relPath of dropzoneFiles) {
      const content = fs.readFileSync(path.join(webSrcDir, relPath), "utf-8");
      expect(content, `${relPath} must adopt ClinicalDropzone`).toContain(
        "ClinicalDropzone"
      );
    }
  });

  it("migrates live Canvas, CTMS, eTMF, Documents, and Tickets views onto ClinicalDataTable / ClinicalInput / ClinicalFieldLayout with zero raw tables", () => {
    for (const relPath of MIGRATED_WEB_CLINICAL_HUB_FILES) {
      const fullPath = path.join(webSrcDir, relPath);
      const content = fs.readFileSync(fullPath, "utf-8");
      expect(
        /\b(?:ClinicalDataTable|ClinicalFieldLayout|ClinicalInput)\b/.test(
          content
        ),
        `${relPath} must adopt ClinicalDataTable, ClinicalFieldLayout, or ClinicalInput from packages/ui`
      ).toBe(true);
      const templateOnly =
        content.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1] || "";
      expect(
        /<table\b/i.test(templateOnly),
        `${relPath} must not render raw <table> markup`
      ).toBe(false);
    }
  });

  it("coordinates retry focus handoff in CanvasErrorAlert.vue (ADR-2676)", () => {
    const canvasErrorSrc = fs.readFileSync(
      path.join(webSrcDir, "components/canvas/CanvasErrorAlert.vue"),
      "utf-8"
    );
    expect(canvasErrorSrc).toContain("handoffRetryFocus");
  });

  it("wires shared use2DGrid roving tabindex across all eight EXEMPT_2D_CLINICAL_MATRICES", () => {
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

  it("eliminates all raw modal/drawer overlay markup and native dialog roles across apps/web/src", () => {
    const webVueFiles = walkFiles(webSrcDir, [".vue"]);
    const rawOverlayTagRe =
      /<(?:div|section|aside)\b[^>]*class=["'][^"']*(?:(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)|overlay-backdrop)/i;
    const rawDialogRoleRe =
      /<(?:div|section|aside)\b[^>]*\brole=["'](?:alert)?dialog["']/i;

    const offenders: string[] = [];
    for (const file of webVueFiles) {
      const src = fs.readFileSync(file, "utf-8");
      const tmpl = src.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1];
      if (!tmpl) continue;
      if (rawOverlayTagRe.test(tmpl) || rawDialogRoleRe.test(tmpl)) {
        offenders.push(path.relative(appRoot, file));
      }
    }
    expect(offenders).toEqual([]);
  });
});
