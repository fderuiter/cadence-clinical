import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
  collectDefinedCssVars,
  contrastRatio,
  extractVarUsagesWithoutFallback,
  findHardcodedColorLiterals,
  loadUiDesignTokens,
  parseCssBlockVars,
  parseRuleProps,
  resolveCssColorExpr,
  walkFiles,
} from "ui/vitest";
import { walkCssRuleBlocks } from "../../../../scripts/eslint/shared.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, "../..");
const portalSrcDir = path.join(appRoot, "src");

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
];

function readSfcStyleText(filePath) {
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
}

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

describe("apps/subject-portal Design System Harmony", () => {
  const { lightTheme, darkTheme, uiDefinedVars } = loadUiDesignTokens();
  const portalStyleCss = fs.readFileSync(
    path.join(portalSrcDir, "style.css"),
    "utf-8"
  );

  it("consumes shared packages/ui tokens and utilities without duplicating :root aliases, resets, or global primitives", () => {
    const portalAliases = parseCssBlockVars(portalStyleCss, /:root\s*\{/);
    for (const alias of REQUIRED_SHARED_ALIASES) {
      expect(
        portalAliases[alias],
        `apps/subject-portal/src/style.css must not duplicate ${alias}`
      ).toBeUndefined();
    }

    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must import tokens.css"
    ).toContain('@import "../../../packages/ui/tokens.css";');
    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must import responsive.css"
    ).toContain('@import "../../../packages/ui/responsive.css";');
    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must not duplicate * reset"
    ).not.toMatch(/(?:^|\n)\*\s*\{/);
    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must not duplicate .form-actions"
    ).not.toMatch(/\.form-actions\s*\{/);
    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must not duplicate .btn-primary"
    ).not.toMatch(/(?:^|\n)\.btn-primary\s*\{/);
    expect(
      portalStyleCss,
      "apps/subject-portal/src/style.css must not redeclare .touch-target"
    ).not.toMatch(/\.(?:min-)?touch-target(?:-interactive)?\b/);
  });

  it("never uses --semantic-color-ai* tokens anywhere in apps/subject-portal/src", () => {
    const statusBlocks =
      portalStyleCss.match(
        /\.(status-[a-z-]+|validation-[a-z-]+|sync-badge|has-error|lookup-[a-z-]+)[^{]*\{[^}]*\}/g
      ) || [];
    for (const block of statusBlocks) {
      expect(block).not.toContain("--semantic-color-ai");
    }

    const sourceFiles = walkFiles(portalSrcDir, [".vue", ".css", ".js", ".ts"]);
    const unauthorizedAiTokenFiles = [];
    for (const file of sourceFiles) {
      const rel = path.relative(appRoot, file).split(path.sep).join("/");
      const text = fs
        .readFileSync(file, "utf-8")
        .replace(/\/\*[\s\S]*?\*\//g, "");
      if (/--(?:semantic-)?color-ai(?:-[a-zA-Z0-9_-]+)?\b/.test(text)) {
        unauthorizedAiTokenFiles.push(rel);
      }
    }
    expect(unauthorizedAiTokenFiles).toEqual([]);
  });

  it("reports zero unresolved CSS variable references without fallbacks across apps/subject-portal/src", () => {
    const portalDefined = new Set([
      ...uiDefinedVars,
      ...collectDefinedCssVars(portalStyleCss),
    ]);
    const portalFiles = walkFiles(portalSrcDir, [".js", ".ts", ".vue", ".css"]);

    const unresolved = [];
    for (const file of portalFiles) {
      const content = fs.readFileSync(file, "utf-8");
      const localDefs = collectDefinedCssVars(content);
      for (const varName of extractVarUsagesWithoutFallback(content)) {
        if (!portalDefined.has(varName) && !localDefs.has(varName)) {
          unresolved.push(`${path.relative(appRoot, file)} -> ${varName}`);
        }
      }
    }
    expect(unresolved).toEqual([]);
  });

  it("achieves >= 4.5:1 WCAG AA contrast on portal .sync-badge in light and dark themes", () => {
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
  });

  it("scans apps/subject-portal/src for zero font-variant-numeric: normal overrides and full surface adoption", () => {
    const portalVueFiles = walkFiles(portalSrcDir, [".vue"]);
    const portalSourceFiles = walkFiles(portalSrcDir, [
      ".vue",
      ".css",
      ".js",
      ".ts",
    ]);

    const overridingTabularNums = portalSourceFiles
      .filter((file) =>
        /font-variant-numeric\s*:\s*normal\b|fontVariantNumeric\s*:\s*["'`]normal["'`]/.test(
          fs.readFileSync(file, "utf-8")
        )
      )
      .map((file) => path.relative(appRoot, file));
    expect(overridingTabularNums).toEqual([]);

    const redundantTableRuleFiles = [];
    const emptyStyleTagFiles = [];
    for (const file of portalVueFiles) {
      const content = fs.readFileSync(file, "utf-8");
      if (/<style\b(?![^>]*\bsrc\s*=)[^>]*>\s*<\/style>/.test(content)) {
        emptyStyleTagFiles.push(path.relative(appRoot, file));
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
              `${path.relative(appRoot, file)} (${selector.replace(/\s+/g, " ")})`
            );
          }
        }
      }
    }
    expect(redundantTableRuleFiles).toEqual([]);
    expect(emptyStyleTagFiles).toEqual([]);

    const expectedPortalAdoptions = [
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
      [path.join(portalSrcDir, "components/PortalHeader.vue"), "tabular-nums"],
      [path.join(portalSrcDir, "views/WalletView.vue"), "tabular-nums"],
    ];
    for (const [filePath, needle] of expectedPortalAdoptions) {
      expect(
        fs.readFileSync(filePath, "utf-8"),
        `${path.relative(appRoot, filePath)} must contain ${needle}`
      ).toContain(needle);
    }
  });

  it("aligns portal body typography, Inter stylistic sets, and zero sub-12px / custom font stacks", () => {
    const portalBody = parseRuleProps(portalStyleCss, /(?:^|\n)body\s*\{/);
    expect(portalBody).not.toBeNull();
    expect(portalBody["font-family"]).toBe("var(--semantic-font-family)");
    expect(portalBody["font-feature-settings"]).toContain('"cv05" 1');
    expect(portalBody["font-feature-settings"]).toContain('"cv08" 1');
    expect(portalBody["font-size"]).toContain("--semantic-font-size-md");

    const ignoreTestDirs = new Set([
      "tests",
      "__tests__",
      "node_modules",
      "dist",
      "playwright-report",
      "test-results",
    ]);
    const portalVueFiles = walkFiles(
      portalSrcDir,
      [".vue"],
      ignoreTestDirs
    ).filter((f) => !f.includes(".test.") && !f.includes(".spec."));
    const portalCssFiles = walkFiles(portalSrcDir, [".css"], ignoreTestDirs);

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

    for (const file of [...portalVueFiles, ...portalCssFiles]) {
      const rel = path.relative(appRoot, file);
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

  it("applies --semantic-font-mono and tabular-nums across subject-portal views while preserving fixed DOM IDs", () => {
    const requiredTypographyTargets = [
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
    ];

    for (const target of requiredTypographyTargets) {
      const rel = path.relative(appRoot, target.file);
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

  it("eliminates native alert()/confirm()/prompt(), backdrop suppressions, raw overlays, and raw tables in apps/subject-portal/src", async () => {
    const { parse } = await import("@babel/parser");
    const portalVueFiles = walkFiles(portalSrcDir, [".vue"]);
    const sourceFiles = walkFiles(portalSrcDir, [".js", ".ts", ".vue"]);

    const backdropSuppressionRe =
      /eslint-disable[^\n]*(?:vuejs-accessibility\/click-events-have-key-events|vuejs-accessibility\/no-static-element-interactions)[\s\S]{0,240}?<(?:div|section|aside)\b[^>]*class=["'][^"']*(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)/i;
    const rawOverlayTagRe =
      /<(?:div|section|aside)\b[^>]*class=["'][^"']*(?:(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)|overlay-backdrop)/i;
    const rawDialogRoleRe =
      /<(?:div|section|aside)\b[^>]*\brole=["'](?:alert)?dialog["']/i;

    const backdropViolations = [];
    const overlayOffenders = [];
    for (const file of portalVueFiles) {
      const src = fs.readFileSync(file, "utf-8");
      if (backdropSuppressionRe.test(src)) {
        backdropViolations.push(path.relative(appRoot, file));
      }
      const tmpl = src.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1];
      if (tmpl && (rawOverlayTagRe.test(tmpl) || rawDialogRoleRe.test(tmpl))) {
        overlayOffenders.push(path.relative(appRoot, file));
      }
    }
    expect(backdropViolations).toEqual([]);
    expect(overlayOffenders).toEqual([]);

    const suppressedFiles = [];
    const nativeDialogCalls = [];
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
        const localBindings = collectDeclaredFunctionsAndVars(ast.program);
        const walkAst = (node) => {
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
        };
        walkAst(ast.program);
      }
    }
    expect(suppressedFiles).toEqual([]);
    expect(nativeDialogCalls).toEqual([]);

    const walletSrc = fs.readFileSync(
      path.join(portalSrcDir, "views/WalletView.vue"),
      "utf-8"
    );
    expect(walletSrc).toContain("ClinicalDropzone");

    const complianceSrc = fs.readFileSync(
      path.join(portalSrcDir, "views/ComplianceView.vue"),
      "utf-8"
    );
    expect(
      /\b(?:ClinicalDataTable|ClinicalFieldLayout|ClinicalInput)\b/.test(
        complianceSrc
      )
    ).toBe(true);
    const complianceTemplate =
      complianceSrc.match(/<template\b[^>]*>([\s\S]*?)<\/template>/i)?.[1] ||
      "";
    expect(/<table\b/i.test(complianceTemplate)).toBe(false);

    const portalFeaturesDir = path.join(portalSrcDir, "features");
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
  });

  it("enforces portal heading ink, zero hardcoded color literals, theme bootstrap, viewport-fit=cover, zero emojis, and relative scroll wrappers", () => {
    expect(portalStyleCss).toMatch(
      /h1,\s*h2,\s*h3,\s*h4\s*\{[^}]*color:\s*var\(--text-main\)/s
    );

    const sourceFiles = walkFiles(portalSrcDir, [".vue", ".js", ".ts", ".css"]);
    expect(findHardcodedColorLiterals(sourceFiles, appRoot)).toEqual([]);

    const surfaceAsTextPattern =
      /(?<![-\w])color\s*:\s*var\(--semantic-color-surface\)/;
    expect(portalStyleCss).toContain("var(--semantic-color-text-on-solid)");
    expect(portalStyleCss).toContain("var(--semantic-color-text-on-primary)");
    expect(portalStyleCss).not.toMatch(surfaceAsTextPattern);

    const html = fs.readFileSync(path.join(appRoot, "index.html"), "utf-8");
    expect(
      html,
      "apps/subject-portal/index.html must declare viewport-fit=cover"
    ).toMatch(
      /<meta\s+[^>]*name=["']viewport["'][^>]*content=["'][^"']*viewport-fit=cover[^"']*["']/i
    );
    expect(html).toMatch(
      /<head>[\s\S]*<script src="%BASE_URL%theme-bootstrap\.js"><\/script>[\s\S]*<\/head>/
    );
    const inlineScripts = [
      ...html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi),
    ].filter(([, attrs, body]) => !/\bsrc=/.test(attrs) || body.trim());
    expect(inlineScripts).toEqual([]);

    const portalHeader = fs.readFileSync(
      path.join(portalSrcDir, "components/PortalHeader.vue"),
      "utf-8"
    );
    expect(portalHeader).toContain("ClinicalThemeToggle");

    const emojiRe =
      /\p{Extended_Pictographic}|\p{Regional_Indicator}|[#*0-9]\uFE0F?\u20E3|\u20E3/gu;
    const skipDirs = new Set([
      "node_modules",
      "dist",
      "coverage",
      "playwright-report",
      "test-results",
    ]);
    const allPortalFiles = walkFiles(
      appRoot,
      [".vue", ".ts", ".js", ".mjs", ".cjs", ".css", ".html", ".svg", ".json"],
      skipDirs
    );
    const emojiViolations = [];
    const helperViolations = [];
    for (const f of allPortalFiles) {
      const rel = path.relative(appRoot, f).split(path.sep).join("/");
      const text = fs.readFileSync(f, "utf8");
      emojiRe.lastIndex = 0;
      if (emojiRe.test(text)) emojiViolations.push(rel);
      if (
        rel !== "tests/design_harmony/design_harmony.spec.js" &&
        text.includes("make" + "LucideIcon")
      ) {
        helperViolations.push(rel);
      }
    }
    expect(emojiViolations).toEqual([]);
    expect(helperViolations).toEqual([]);

    const overflowRe = /\boverflow(?:-x)?\s*:\s*(?:auto|scroll)\b/i;
    const posRe = /\bposition\s*:\s*(?:relative|sticky|absolute|fixed)\b/i;
    const scrollFiles = walkFiles(portalSrcDir, [".vue", ".css"]);
    const scrollViolations = [];
    for (const file of scrollFiles) {
      const rel = path.relative(appRoot, file).split(path.sep).join("/");
      const raw = fs.readFileSync(file, "utf-8");
      const cssBlocks = file.endsWith(".css")
        ? [raw]
        : [...raw.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi)].map(
            (m) => m[1]
          );
      for (const css of cssBlocks) {
        walkCssRuleBlocks(css, ({ rawSelectorText, body }) => {
          if (overflowRe.test(body) && !posRe.test(body)) {
            scrollViolations.push(`${rel} (${rawSelectorText.trim()})`);
          }
        });
      }
      if (file.endsWith(".vue")) {
        for (const m of raw.matchAll(/\bstyle\s*=\s*"([^"]*)"/gi)) {
          if (overflowRe.test(m[1]) && !posRe.test(m[1])) {
            scrollViolations.push(`${rel} (inline style="${m[1]}")`);
          }
        }
      }
    }
    expect(scrollViolations).toEqual([]);
  });
});
