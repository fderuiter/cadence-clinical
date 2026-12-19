import crypto from "crypto";
import fs from "fs";
import os from "os";
import path from "path";
import { fileURLToPath } from "url";
import { createMarkdownRenderer } from "vitepress";
import { afterEach, describe, expect, it } from "vitest";

import { buildPortalCspContent, injectHashedPortalCsp } from "./csp.mjs";
import portalConfig from "./config.mjs";
import {
  compileMermaidToSvg,
  decodeMermaidEntities,
  validateMermaidSyntax,
} from "./mermaidCompiler.mjs";

import {
  assertThemeLinksExist,
  dualHeadingAnchorsPlugin,
  extractMarkdownAnchors,
  githubSlugify,
  mermaidFencePlugin,
  repoLinksPlugin,
  toRepoUrl,
  vitepressSlugify,
} from "./repoLinks.mjs";
import { createRequire } from "module";
import rootDocsModule from "./rootDocs.cjs";
import {
  buildPortalSearchCatalog,
  parseDocumentationIndex,
  synthesizeSidebarFromIndex,
  toSidebarLink,
} from "./sidebar.mjs";

const require = createRequire(import.meta.url);
const { STAGED_ROOT_DOCS } = rootDocsModule;
const {
  extractMermaidBlocks,
  validatePortalMermaidDiagrams,
} = require("../../scripts/build-docs.js");

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const docsDir = path.resolve(__dirname, "..");
const repoRoot = path.resolve(docsDir, "..");
const indexPath = path.join(docsDir, "DOCUMENTATION_INDEX.md");

function collectSidebarLinks(sidebarOrItems, out = new Set()) {
  if (!sidebarOrItems) return out;
  if (Array.isArray(sidebarOrItems)) {
    for (const item of sidebarOrItems) {
      if (item.link) {
        out.add(item.link.split("#")[0]);
      }
      if (item.items) {
        collectSidebarLinks(item.items, out);
      }
    }
    return out;
  }

  for (const sectionItems of Object.values(sidebarOrItems)) {
    collectSidebarLinks(sectionItems, out);
  }
  return out;
}

describe("VitePress navigation synthesis and link/anchor plugins", () => {
  const tempDirs = [];

  function makeTempWorkspace() {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "cadence-vitepress-"));
    tempDirs.push(dir);
    return dir;
  }

  afterEach(() => {
    while (tempDirs.length > 0) {
      const dir = tempDirs.pop();
      fs.rmSync(dir, { recursive: true, force: true });
    }
  });

  it("includes all active non-ADR pages from docs/DOCUMENTATION_INDEX.md across route-scoped sidebars", () => {
    const indexContent = fs.readFileSync(indexPath, "utf-8");
    const parsedEntries = parseDocumentationIndex(indexContent, {
      docsDir,
      repoRoot,
    });

    const activeDocsAndHomeRoutes = new Set(
      parsedEntries
        .filter(
          (entry) =>
            ["Normative", "Current", "Generated"].includes(entry.status) &&
            entry.section !== "Architecture decision records" &&
            (!entry.rawHref.startsWith("../") ||
              entry.rawHref === "../README.md") &&
            entry.link.startsWith("/") &&
            !entry.fromDescription
        )
        .map((entry) => entry.link.split("#")[0])
    );

    const stagedNonReadmeEntries = Object.entries(STAGED_ROOT_DOCS).filter(
      ([src]) => src !== "README.md"
    );
    expect(stagedNonReadmeEntries.length).toBeGreaterThan(0);
    const seenStagedRoutes = new Set();
    for (const [src, dest] of stagedNonReadmeEntries) {
      expect(
        fs.existsSync(path.join(repoRoot, src)),
        `Expected staged root doc ${src} to exist on disk`
      ).toBe(true);
      const route = `/${dest.replace(/\.md$/i, "")}`;
      expect(
        seenStagedRoutes.has(route),
        `Expected unique portal route for staged root doc ${src} -> ${route}`
      ).toBe(false);
      seenStagedRoutes.add(route);
    }
    expect(activeDocsAndHomeRoutes.size).toBeGreaterThanOrEqual(75);

    const allActiveNonAdrPortalRoutes = new Set(
      parsedEntries
        .filter(
          (entry) =>
            ["Normative", "Current", "Generated"].includes(entry.status) &&
            entry.section !== "Architecture decision records" &&
            entry.link.startsWith("/") &&
            !entry.fromDescription
        )
        .map((entry) => entry.link.split("#")[0])
    );

    // Every active root guide/policy in the index is one of the staged root docs. All 7 stay staged, but
    // CONTEXT.md is indexed as Historical since the 2+8 foundation (#6389), so 6 of them are active portal routes.
    const activeStagedRootRoutes = new Set(
      parsedEntries
        .filter(
          (entry) =>
            ["Normative", "Current", "Generated"].includes(entry.status) &&
            entry.rawHref.startsWith("../") &&
            entry.rawHref !== "../README.md" &&
            entry.link.startsWith("/") &&
            !entry.fromDescription
        )
        .map((entry) => entry.link.split("#")[0])
    );
    const stagedRootRoutes = new Set(
      Object.entries(STAGED_ROOT_DOCS)
        .filter(([src]) => src !== "README.md")
        .map(([, dest]) => `/${dest.replace(/\.md$/, "")}`)
    );
    for (const route of activeStagedRootRoutes) {
      expect(stagedRootRoutes.has(route), `${route} is staged`).toBe(true);
    }
    expect(activeStagedRootRoutes.size).toBeGreaterThan(0);
    expect(activeStagedRootRoutes.size).toBeLessThanOrEqual(
      stagedRootRoutes.size
    );
    expect(activeStagedRootRoutes.has("/CONTEXT")).toBe(false);

    // Active docs/ + home pages plus the active staged root guides/policies
    expect(allActiveNonAdrPortalRoutes.size).toBe(
      activeDocsAndHomeRoutes.size + activeStagedRootRoutes.size
    );

    const sidebar = synthesizeSidebarFromIndex(indexPath, {
      docsDir,
      repoRoot,
    });
    expect(Array.isArray(sidebar)).toBe(false);
    expect(typeof sidebar).toBe("object");

    const sidebarLinks = collectSidebarLinks(sidebar);

    for (const route of allActiveNonAdrPortalRoutes) {
      expect(
        sidebarLinks.has(route),
        `Expected route-scoped sidebars to contain ${route}`
      ).toBe(true);
    }

    // Key previously omitted pages and both Portal Home + staged README are present
    expect(sidebarLinks.has("/")).toBe(true);
    expect(sidebarLinks.has("/README")).toBe(true);
    expect(sidebarLinks.has("/CONTEXT")).toBe(true);
    expect(sidebarLinks.has("/CONTRIBUTING")).toBe(true);
    expect(sidebarLinks.has("/SECURITY")).toBe(true);
    expect(sidebarLinks.has("/SUPPORT")).toBe(true);
    expect(sidebarLinks.has("/api/kernel")).toBe(true);
    expect(sidebarLinks.has("/api/execution_forms")).toBe(true);
    expect(sidebarLinks.has("/api/intelligence")).toBe(true);
    expect(sidebarLinks.has("/schema/README")).toBe(true);
    expect(sidebarLinks.has("/schema/kernel")).toBe(true);
    expect(sidebarLinks.has("/ux/CLINICAL_CANVAS")).toBe(true);
    expect(sidebarLinks.has("/web/API_MIGRATION")).toBe(true);
    expect(sidebarLinks.has("/blog/")).toBe(true);
    expect(sidebarLinks.has("/api/")).toBe(true);
    expect(sidebarLinks.has("/components/")).toBe(true);
    expect(
      collectSidebarLinks(sidebar["/"]).has("/PYTHON_REFERENCE_INVENTORY")
    ).toBe(false);
    expect(sidebarLinks.has("/migration/")).toBe(true);

    // Subdirectory hub links are normalized to trailing slashes rather than /.../index
    expect(sidebarLinks.has("/blog/index")).toBe(false);
    expect(sidebarLinks.has("/api/index")).toBe(false);
    expect(sidebarLinks.has("/components/index")).toBe(false);
    expect(sidebarLinks.has("/adr/index")).toBe(false);
    expect(sidebarLinks.has("/migration/index")).toBe(false);

    // Every canonical route prefix has >= 1 non-empty group and every group omits boolean
    // collapsed flags to avoid nested button controls
    const canonicalRoutePrefixes = [
      "/",
      "/adr/",
      "/api/",
      "/blog/",
      "/components/",
      "/kernel/",
      "/openapi/",
      "/schema/",
      "/SDLC/",
      "/CDISC/",
      "/agents/",
      "/specs/",
      "/strategy/",
      "/ux/",
      "/ai/",
      "/migration/",
      "/architecture/repository-migration/",
    ];
    for (const prefix of canonicalRoutePrefixes) {
      expect(
        Array.isArray(sidebar[prefix]) && sidebar[prefix].length >= 1,
        `Expected canonical route prefix "${prefix}" to have >= 1 sidebar group`
      ).toBe(true);
      for (const group of sidebar[prefix]) {
        expect(
          Array.isArray(group.items) && group.items.length > 0,
          `Expected sidebar group "${group.text}" under "${prefix}" to be non-empty`
        ).toBe(true);
      }
    }

    const allSidebarGroups = Object.values(sidebar).flat();
    for (const group of allSidebarGroups) {
      expect(
        "collapsed" in group,
        `Expected sidebar group "${group.text}" to omit boolean collapsed flag`
      ).toBe(false);
    }

    // Verify each route prefix is compact rather than repeating all 600+ portal links
    const rootLinks = collectSidebarLinks(sidebar["/"]);
    expect(rootLinks.size).toBeLessThan(45);

    const adrLinks = collectSidebarLinks(sidebar["/adr/"]);
    expect(adrLinks.has("/adr/")).toBe(true);
    expect(adrLinks.has("/adr/TEMPLATE")).toBe(true);
    expect(adrLinks.has("/adr/legacy-index")).toBe(true);
    expect(
      adrLinks.has(
        "/adr/2026-09-29-clinical-kernel-modular-monolith-architecture"
      )
    ).toBe(true);
    expect(adrLinks.has("/adr/2023-01-01-neo4j-graph-database")).toBe(false);

    const adrDomainSlugs = [
      "kernel",
      "platform",
      "security",
      "standards",
      "operations",
      "compliance",
      "frontend",
      "tooling",
    ];
    let kernelDomainAdrCount = 0;
    for (const slug of adrDomainSlugs) {
      expect(
        adrLinks.has(`/adr/${slug}/`),
        `Expected /adr/ sidebar to contain domain hub /adr/${slug}/`
      ).toBe(true);
      const domainDir = path.join(docsDir, "adr", slug);
      const onDiskAdrs = fs
        .readdirSync(domainDir)
        .filter(
          (f) =>
            f.endsWith(".md") &&
            !["index.md", "TEMPLATE.md", "README.md"].includes(f)
        );
      if (slug === "kernel") {
        kernelDomainAdrCount = onDiskAdrs.length;
      }
      for (const filename of onDiskAdrs) {
        const expectedRoute = `/adr/${slug}/${filename.replace(/\.md$/i, "")}`;
        expect(
          adrLinks.has(expectedRoute),
          `Expected /adr/ sidebar to autodiscover ${expectedRoute}`
        ).toBe(true);
      }
    }

    // Zero pre-kernel legacy ADRs (< 2026-09-29) leak into /adr/ sidebar
    for (const link of adrLinks) {
      const match = link.match(/^\/adr\/(\d{4}-\d{2}-\d{2})-/);
      if (match) {
        expect(
          match[1] >= "2026-09-29",
          `Unexpected pre-kernel legacy ADR leaked into /adr/ sidebar: ${link}`
        ).toBe(true);
      }
    }

    // Inline Clinical Kernel K-decisions remain bounded (<= 8 inline + kernel shard items + hub/footer)
    const kernelGroup = sidebar["/adr/"].find((g) =>
      /Clinical Kernel/i.test(g.text)
    );
    expect(kernelGroup).toBeDefined();
    expect(kernelGroup.items.length).toBeLessThanOrEqual(
      8 + kernelDomainAdrCount + 2
    );
  });

  it("autodiscovers unindexed domain ADRs and category docs from disk without editing index.md or DOC_INDEX.md", () => {
    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    const tmpAdrDir = path.join(tmpDocs, "adr");
    const tmpPlatformAdrDir = path.join(tmpAdrDir, "platform");
    const tmpApiDir = path.join(tmpDocs, "api");
    const tmpSdlcDir = path.join(tmpDocs, "SDLC");
    fs.mkdirSync(tmpPlatformAdrDir, { recursive: true });
    fs.mkdirSync(tmpApiDir, { recursive: true });
    fs.mkdirSync(tmpSdlcDir, { recursive: true });

    fs.writeFileSync(
      path.join(tmpDocs, "DOCUMENTATION_INDEX.md"),
      [
        "# Documentation Index",
        "",
        "## Category documentation shards",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "| [REST API reference index](api/DOC_INDEX.md) | Generated | Per-service REST API docs |",
        "| [SDLC, validation and GxP index](SDLC/INDEX.md) | Current | Validation and GxP artifacts |",
        "",
        "## Architecture decision records",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "| [ADR hub](adr/index.md) | Current | Static ADR hub |",
        "| [Platform ADRs](adr/platform/index.md) | Current | Platform shard |",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpAdrDir, "index.md"),
      "# Architectural Decision Records (Index)\n\n### 1. Core Platform & Execution Engine\n"
    );
    // Intentionally omit 2026-12-17-synthetic-test.md from platform/index.md
    fs.writeFileSync(
      path.join(tmpPlatformAdrDir, "index.md"),
      "# Core Platform & Execution Engine ADRs (`platform`)\n\n## Decisions\n\n"
    );
    fs.writeFileSync(
      path.join(tmpPlatformAdrDir, "2026-12-17-synthetic-test.md"),
      "# ADR-PLATFORM-20261217-synthetic-test: Synthetic Platform Decision\n\n- **Status:** Accepted\n"
    );

    // Intentionally omit synthetic_service.md from api/DOC_INDEX.md
    fs.writeFileSync(
      path.join(tmpApiDir, "index.md"),
      "# REST API Reference\n\nOverview.\n"
    );
    fs.writeFileSync(
      path.join(tmpApiDir, "DOC_INDEX.md"),
      [
        "# REST API Reference Index",
        "",
        "## Developing and running",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "| [REST API reference](index.md) | Generated | Overview |",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpApiDir, "synthetic_service.md"),
      "# Synthetic Service API\n\nGenerated endpoint reference.\n"
    );

    // Mirror docs/SDLC/INDEX.md starting with "## Developing and running" before "## Requirements, validation and GxP",
    // and intentionally omit synthetic_gxp_guide.md from SDLC/INDEX.md
    fs.writeFileSync(
      path.join(tmpSdlcDir, "07_Operations_Deployment_Guide.md"),
      "# Operations and Deployment Guide\n\nBaseline runbook.\n"
    );
    fs.writeFileSync(
      path.join(tmpSdlcDir, "INDEX.md"),
      [
        "# SDLC, Validation & GxP Index",
        "",
        "## Developing and running",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "| [Operations and deployment guide](07_Operations_Deployment_Guide.md) | Baseline | Deployment topology |",
        "",
        "## Requirements, validation and GxP",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpSdlcDir, "synthetic_gxp_guide.md"),
      "# Synthetic GxP Validation Guide\n\nUnindexed SDLC document.\n"
    );

    const tmpIndexPath = path.join(tmpDocs, "DOCUMENTATION_INDEX.md");
    const parsedEntries = parseDocumentationIndex(
      fs.readFileSync(tmpIndexPath, "utf-8"),
      {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
      }
    );
    const sidebar = synthesizeSidebarFromIndex(tmpIndexPath, {
      docsDir: tmpDocs,
      repoRoot: tmpRepo,
    });
    const catalog = buildPortalSearchCatalog(tmpIndexPath, {
      docsDir: tmpDocs,
      repoRoot: tmpRepo,
    });

    const adrLinks = collectSidebarLinks(sidebar["/adr/"]);
    expect(adrLinks.has("/adr/platform/2026-12-17-synthetic-test")).toBe(true);
    const domainLogGroup = sidebar["/adr/"].find(
      (g) => g.text === "Domain Decision Logs"
    );
    expect(domainLogGroup.items).toContainEqual({
      text: "ADR-PLATFORM-20261217-synthetic-test: Synthetic Platform Decision",
      link: "/adr/platform/2026-12-17-synthetic-test",
    });

    const apiLinks = collectSidebarLinks(sidebar["/api/"]);
    expect(apiLinks.has("/api/synthetic_service")).toBe(true);
    const apiGroup = sidebar["/api/"].find(
      (g) => g.text === "REST API Reference"
    );
    expect(apiGroup.items).toContainEqual({
      text: "Synthetic Service API",
      link: "/api/synthetic_service",
    });

    const syntheticSdlcEntry = parsedEntries.find(
      (entry) => entry.link === "/SDLC/synthetic_gxp_guide"
    );
    expect(syntheticSdlcEntry).toBeDefined();
    expect(syntheticSdlcEntry.section).toBe("Requirements, validation and GxP");
    const sdlcLinks = collectSidebarLinks(sidebar["/SDLC/"]);
    expect(sdlcLinks.has("/SDLC/synthetic_gxp_guide")).toBe(true);
    const sdlcGroup = sidebar["/SDLC/"].find(
      (g) => g.text === "GxP & Validation"
    );
    expect(sdlcGroup.items).toContainEqual({
      text: "Synthetic GxP Validation Guide",
      link: "/SDLC/synthetic_gxp_guide",
    });
    const rootDevGroup = sidebar["/"]?.find(
      (g) => g.text === "Developing & Running"
    );
    expect(
      rootDevGroup?.items.some(
        (item) => item.link === "/SDLC/synthetic_gxp_guide"
      ) ?? false
    ).toBe(false);

    expect(
      catalog.shouldIndexPage(
        "adr/platform/2026-12-17-synthetic-test.md",
        null,
        "# ADR-PLATFORM-20261217-synthetic-test: Synthetic Platform Decision\n\n- **Status:** Accepted\n"
      )
    ).toBe(true);
    expect(
      catalog.shouldIndexPage(
        "api/synthetic_service.md",
        null,
        "# Synthetic Service API\n\nGenerated endpoint reference.\n"
      )
    ).toBe(true);
    expect(
      catalog.shouldIndexPage(
        "SDLC/synthetic_gxp_guide.md",
        null,
        "# Synthetic GxP Validation Guide\n\nUnindexed SDLC document.\n"
      )
    ).toBe(true);
  });

  it("synthesizes the Engineering Blog group from published frontmatter newest-first under /blog/ and excludes draft blog posts", () => {
    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    const tmpBlog = path.join(tmpDocs, "blog");
    fs.mkdirSync(tmpBlog, { recursive: true });

    fs.writeFileSync(path.join(tmpBlog, "index.md"), "# Engineering Blog\n");
    fs.writeFileSync(
      path.join(tmpBlog, "2026-11-19-alpha-slug.md"),
      '---\ntitle: "Updated Frontmatter Title Older"\ndate: "2026-09-29"\ndraft: false\n---\n# Heading\n'
    );
    fs.writeFileSync(
      path.join(tmpBlog, "2026-09-29-zeta-slug.md"),
      '---\ntitle: "Updated Frontmatter Title Newer"\ndate: "2026-11-20"\ndraft: false\n---\n# Heading\n'
    );
    fs.writeFileSync(
      path.join(tmpBlog, "2026-11-25-draft.md"),
      '---\ntitle: "Draft Post"\ndate: "2026-11-25"\ndraft: true\n---\n# Draft Post\n'
    );

    const sampleIndex = [
      "# Documentation Index",
      "",
      "## Engineering blog",
      "",
      "| Document | Status | What it is |",
      "| --- | --- | --- |",
      "| [Stale Older Label](blog/2026-11-19-alpha-slug.md) | Current | Older milestone |",
      "| [Cadence Engineering Blog](blog/index.md) | Current | Blog overview |",
      "| [Stale Newer Label](blog/2026-09-29-zeta-slug.md) | Current | Newer milestone |",
      "| [Draft Post](blog/2026-11-25-draft.md) | Current | Draft milestone |",
      "",
    ].join("\n");

    const parsed = parseDocumentationIndex(sampleIndex, {
      docsDir: tmpDocs,
      repoRoot: tmpRepo,
    });
    expect(parsed.some((e) => e.rawHref.includes("2026-11-25-draft.md"))).toBe(
      false
    );

    const sidebar = synthesizeSidebarFromIndex(
      path.join(tmpDocs, "DOCUMENTATION_INDEX.md"),
      {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
        indexContent: sampleIndex,
      }
    );

    const blogSection = sidebar["/blog/"];
    expect(blogSection).toBeDefined();
    const blogGroup = blogSection.find((g) => g.text === "Engineering Blog");
    expect(blogGroup).toBeDefined();
    expect(blogGroup.collapsed).toBeUndefined();
    expect("collapsed" in blogGroup).toBe(false);
    expect(blogGroup.items).toEqual([
      { text: "All Engineering Posts", link: "/blog/" },
      {
        text: "Updated Frontmatter Title Newer",
        link: "/blog/2026-09-29-zeta-slug",
      },
      {
        text: "Updated Frontmatter Title Older",
        link: "/blog/2026-11-19-alpha-slug",
      },
    ]);
  });

  it("scopes REST API, Data Model, and Historical sections to their own prefixes without mixing generated and archive pages", () => {
    const sidebar = synthesizeSidebarFromIndex(indexPath, {
      docsDir,
      repoRoot,
    });

    const apiGroup = sidebar["/api/"]?.find(
      (g) => g.text === "REST API Reference"
    );
    const schemaGroup = sidebar["/schema/"]?.find(
      (g) => g.text === "Data Model Reference"
    );
    const historicalGroup = sidebar["/migration/"]?.find(
      (g) => g.text === "Historical & Migration Records"
    );

    expect(apiGroup).toBeDefined();
    expect(apiGroup.items[0].link).toBe("/api/");

    expect(schemaGroup).toBeDefined();
    expect(schemaGroup.items[0].link).toBe("/schema/README");
    expect(schemaGroup.items.length).toBeGreaterThanOrEqual(18);

    expect(historicalGroup).toBeDefined();
    expect(historicalGroup.items[0].link).toBe("/migration/");
    expect(historicalGroup.items[1].link.startsWith("/migration/")).toBe(true);

    const archiveLinks = collectSidebarLinks(sidebar["/migration/"]);
    expect(archiveLinks.has("/PYTHON_REFERENCE_INVENTORY")).toBe(true);
    expect(archiveLinks.has("/api/kernel")).toBe(false);
    expect(archiveLinks.has("/schema/kernel")).toBe(false);
    expect(archiveLinks.has("/adr/2023-01-01-neo4j-graph-database")).toBe(
      false
    );
  });

  it("automatically places a newly added active Start here document row from ROOT_INDEX.md into the / sidebar", () => {
    const rootShardPath = path.join(docsDir, "ROOT_INDEX.md");
    const originalRootShard = fs.readFileSync(rootShardPath, "utf-8");
    const modifiedRootShard = originalRootShard.replace(
      "| [CONTRIBUTING.md](../CONTRIBUTING.md) |",
      "| [CONTRIBUTING.md](../CONTRIBUTING.md) |\n| [New Onboarding Guide](ONBOARDING_TEST_GUIDE.md) | Current | Step-by-step evaluator walkthrough |"
    );

    const sidebar = synthesizeSidebarFromIndex(indexPath, {
      docsDir,
      repoRoot,
      shardOverrides: { "ROOT_INDEX.md": modifiedRootShard },
    });

    const startHere = sidebar["/"]?.find((g) => g.text === "Start Here");
    expect(startHere).toBeDefined();
    expect(
      startHere.items.some((item) => item.link === "/ONBOARDING_TEST_GUIDE")
    ).toBe(true);
  });

  it("aggregates new domain-sharded ADRs under docs/adr/<domain>/index.md into /adr/ sidebar and search while excluding legacy-index.md from search", () => {
    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    const tmpAdrDir = path.join(tmpDocs, "adr");
    const tmpSecurityDir = path.join(tmpAdrDir, "security");
    fs.mkdirSync(tmpSecurityDir, { recursive: true });

    fs.writeFileSync(
      path.join(tmpDocs, "DOCUMENTATION_INDEX.md"),
      [
        "# Documentation Index",
        "",
        "## Architecture decision records",
        "",
        "| Document | Status | What it is |",
        "| --- | --- | --- |",
        "| [ADR hub](adr/index.md) | Current | Hub |",
        "| [Frozen legacy ADRs](adr/legacy-index.md) | Historical | Frozen legacy ADRs |",
        "| [Security ADRs](adr/security/index.md) | Current | Domain shard security |",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpAdrDir, "index.md"),
      "# Architectural Decision Records (Index)\n\nStatic ADR hub.\n"
    );
    fs.writeFileSync(
      path.join(tmpAdrDir, "legacy-index.md"),
      "# Legacy ADRs\n\n### 2. API Gateway, Security & Identity\n\n- [ADR-2680: Legacy Security Rule](2026-11-10-legacy-security-rule.md) (2026-11-10)\n"
    );
    fs.writeFileSync(
      path.join(tmpAdrDir, "2026-11-10-legacy-security-rule.md"),
      "# ADR-2680: Legacy Security Rule\n\n- **Status:** Accepted\n"
    );
    fs.writeFileSync(
      path.join(tmpSecurityDir, "index.md"),
      [
        "# API Gateway, Security & Identity ADRs (`security`)",
        "",
        "## Decisions",
        "",
        "- [ADR-SECURITY-20261127-zero-trust-token-binding: Zero Trust Token Binding](2026-11-27-zero-trust-token-binding.md) (2026-11-27)",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpSecurityDir, "2026-11-27-zero-trust-token-binding.md"),
      "# ADR-SECURITY-20261127-zero-trust-token-binding: Zero Trust Token Binding\n\n- **Status:** Accepted\n"
    );

    const tmpIndexPath = path.join(tmpDocs, "DOCUMENTATION_INDEX.md");
    const sidebar = synthesizeSidebarFromIndex(tmpIndexPath, {
      docsDir: tmpDocs,
      repoRoot: tmpRepo,
    });
    const adrLinks = collectSidebarLinks(sidebar["/adr/"]);
    expect(
      adrLinks.has("/adr/security/2026-11-27-zero-trust-token-binding")
    ).toBe(true);
    expect(adrLinks.has("/adr/security/")).toBe(true);
    expect(adrLinks.has("/adr/legacy-index")).toBe(true);

    const catalog = buildPortalSearchCatalog(tmpIndexPath, {
      docsDir: tmpDocs,
      repoRoot: tmpRepo,
    });
    expect(catalog.shouldIndexPage("adr/legacy-index.md")).toBe(false);
    expect(catalog.shouldIndexPage("adr/security/index.md")).toBe(true);
    expect(
      catalog.shouldIndexPage(
        "adr/security/2026-11-27-zero-trust-token-binding.md"
      )
    ).toBe(true);
  });

  it("rewrites excluded SDLC/03_API_Integration_Specification.md links to GitHub while keeping staged root docs internal", () => {
    expect(Object.keys(STAGED_ROOT_DOCS).sort()).toEqual([
      "AGENTS.md",
      "ARCHITECTURE.md",
      "CONTEXT.md",
      "CONTRIBUTING.md",
      "LICENSE",
      "README.md",
      "SECURITY.md",
      "SUPPORT.md",
    ]);

    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    const tmpSdlc = path.join(tmpDocs, "SDLC");
    const tmpPkg = path.join(tmpRepo, "packages", "kernel");
    fs.mkdirSync(tmpSdlc, { recursive: true });
    fs.mkdirSync(tmpPkg, { recursive: true });

    for (const [src, dest] of Object.entries(STAGED_ROOT_DOCS)) {
      fs.writeFileSync(path.join(tmpRepo, src), `# ${src}\n`);
      fs.writeFileSync(path.join(tmpDocs, dest), `# ${dest}\n`);
    }
    fs.writeFileSync(path.join(tmpPkg, "README.md"), "# Kernel Package\n");
    fs.writeFileSync(path.join(tmpRepo, ".env.example"), "FOO=bar\n");
    fs.writeFileSync(
      path.join(tmpSdlc, "03_API_Integration_Specification.md"),
      "# Baseline API Spec\n"
    );

    expect(toRepoUrl("../CONTEXT.md", tmpDocs, tmpDocs, tmpRepo)).toBe(
      "CONTEXT.md"
    );
    expect(
      toRepoUrl("../../CONTRIBUTING.md#local-checks", tmpSdlc, tmpDocs, tmpRepo)
    ).toBe("../CONTRIBUTING.md#local-checks");
    expect(toRepoUrl("../README.md#overview", tmpDocs, tmpDocs, tmpRepo)).toBe(
      "README.md#overview"
    );
    expect(toRepoUrl("../LICENSE", tmpDocs, tmpDocs, tmpRepo)).toBe(
      "LICENSE.md"
    );

    expect(
      toRepoUrl(
        "SDLC/03_API_Integration_Specification.md#endpoints",
        tmpDocs,
        tmpDocs,
        tmpRepo
      )
    ).toBe(
      "https://github.com/fderuiter/cadence-clinical/blob/main/docs/SDLC/03_API_Integration_Specification.md#endpoints"
    );
    expect(
      toSidebarLink("SDLC/03_API_Integration_Specification.md", {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
      })
    ).toBe(
      "https://github.com/fderuiter/cadence-clinical/blob/main/docs/SDLC/03_API_Integration_Specification.md"
    );
    expect(
      toSidebarLink("/blog/index", {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
      })
    ).toBe("/blog/");
    expect(
      toSidebarLink("/adr/index.md#decisions", {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
      })
    ).toBe("/adr/#decisions");
    expect(
      toSidebarLink("/index.md", {
        docsDir: tmpDocs,
        repoRoot: tmpRepo,
      })
    ).toBe("/");

    expect(
      toRepoUrl("../packages/kernel/README.md", tmpDocs, tmpDocs, tmpRepo)
    ).toBe(
      "https://github.com/fderuiter/cadence-clinical/blob/main/packages/kernel/README.md"
    );
    expect(toRepoUrl("../.env.example", tmpDocs, tmpDocs, tmpRepo)).toBe(
      "https://github.com/fderuiter/cadence-clinical/blob/main/.env.example"
    );
  });

  it("emits both VitePress and GitHub heading anchor IDs and renders deferred mermaid containers", async () => {
    const tmpDir = makeTempWorkspace();
    const md = await createMarkdownRenderer(tmpDir);
    md.use(mermaidFencePlugin);
    md.use(dualHeadingAnchorsPlugin);

    const html = md.render(
      [
        "# Sample Reference",
        "",
        "## 15. Roadmap",
        "",
        "## kernel.activity_entries",
        "",
        "## How the RTM decides a requirement's state",
        "",
        "## `packages/ddf`",
        "",
        "Artifact `gxp-test-evidence-${{ github.run_id }}`.",
        "",
        "```mermaid",
        "flowchart LR",
        "  A[Kernel] --> B[PostgreSQL]",
        "```",
      ].join("\n"),
      { relativePath: "sample.md" }
    );

    // Primary VitePress IDs remain intact
    expect(html).toContain('id="_15-roadmap"');
    expect(html).toContain('id="kernel-activity-entries"');

    // Secondary GitHub-compatible IDs are emitted inside headings
    expect(html).toContain('id="15-roadmap"');
    expect(html).toContain('id="kernelactivity_entries"');
    expect(html).toContain('id="how-the-rtm-decides-a-requirements-state"');
    expect(html).toContain('id="packagesddf"');
    expect(html).toContain("<code v-pre");

    // Mermaid fences compile static accessible SVGs inside v-pre containers
    expect(html).toContain('<div class="mermaid" v-pre><svg ');
    expect(html).toContain('role="img"');

    // Slug helpers agree with extracted anchor set
    expect(vitepressSlugify("15. Roadmap")).toBe("_15-roadmap");
    expect(githubSlugify("15. Roadmap")).toBe("15-roadmap");
    expect(githubSlugify("kernel.activity_entries")).toBe(
      "kernelactivity_entries"
    );
  });

  it("fails closed in repoLinksPlugin and assertThemeLinksExist for both array and route-keyed sidebars", async () => {
    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    fs.mkdirSync(path.join(tmpDocs, "SDLC"), { recursive: true });

    fs.writeFileSync(
      path.join(tmpDocs, "target.md"),
      "# Target Page\n\n## Valid Heading\n"
    );
    fs.writeFileSync(
      path.join(tmpDocs, "source.md"),
      "# Source Page\n\nSee [Target](target.md#valid-heading).\n"
    );
    fs.writeFileSync(
      path.join(tmpDocs, "SDLC", "03_API_Integration_Specification.md"),
      "# Excluded Baseline\n"
    );

    const md = await createMarkdownRenderer(tmpDocs);
    md.use(repoLinksPlugin, { docsDir: tmpDocs, repoRoot: tmpRepo });

    expect(() =>
      md.render("# Source Page\n\nSee [Valid](target.md#valid-heading).\n", {
        relativePath: "source.md",
      })
    ).not.toThrow();

    expect(() =>
      md.render("# Source Page\n\nSee [Missing](#no-such-heading).\n", {
        relativePath: "source.md",
      })
    ).toThrow(/Broken heading anchor '#no-such-heading'/);

    expect(() =>
      md.render(
        "# Source Page\n\nSee [Missing Cross](target.md#missing-anchor).\n",
        { relativePath: "source.md" }
      )
    ).toThrow(/Broken heading anchor 'target\.md#missing-anchor'/);

    expect(() =>
      assertThemeLinksExist(
        {
          nav: [{ text: "Valid", link: "/target#valid-heading" }],
          sidebar: {
            "/": [
              {
                text: "Section",
                items: [
                  { text: "Broken", link: "/target#missing-sidebar-anchor" },
                ],
              },
            ],
          },
        },
        tmpDocs
      )
    ).toThrow(/missing anchors: \/target#missing-sidebar-anchor/);

    expect(() =>
      assertThemeLinksExist(
        {
          nav: [],
          sidebar: {
            "/SDLC/": [
              {
                text: "Excluded",
                items: [
                  {
                    text: "Spec",
                    link: "/SDLC/03_API_Integration_Specification",
                  },
                ],
              },
            ],
          },
        },
        tmpDocs
      )
    ).toThrow(/missing pages: \/SDLC\/03_API_Integration_Specification/);

    const anchors = extractMarkdownAnchors(
      "# Title\n\n## Duplicate\n\n## Duplicate\n"
    );
    expect(anchors.has("duplicate")).toBe(true);
    expect(anchors.has("duplicate-1")).toBe(true);
  });

  it("validates nested nav dropdown items, trailing-slash directory hubs, and <= 2-click reachability for demos and RSS", () => {
    const tmpRepo = makeTempWorkspace();
    const tmpDocs = path.join(tmpRepo, "docs");
    fs.mkdirSync(path.join(tmpDocs, "api"), { recursive: true });
    fs.writeFileSync(
      path.join(tmpDocs, "api", "index.md"),
      "# API Hub\n\n## Services\n"
    );

    expect(() =>
      assertThemeLinksExist(
        {
          nav: [
            {
              text: "Reference",
              items: [
                { text: "API Hub", link: "/api/#services" },
                { text: "Staff Demo", link: "/demo/" },
                { text: "RSS", link: "/cadence-clinical/feed.xml" },
              ],
            },
          ],
          sidebar: {},
        },
        tmpDocs,
        { base: "/cadence-clinical/" }
      )
    ).not.toThrow();

    expect(() =>
      assertThemeLinksExist(
        {
          nav: [
            {
              text: "Reference",
              items: [{ text: "Missing Nested", link: "/missing-hub/" }],
            },
          ],
          sidebar: {},
        },
        tmpDocs
      )
    ).toThrow(/missing pages: \/missing-hub\//);

    expect(() =>
      assertThemeLinksExist(
        {
          nav: [
            {
              text: "Reference",
              items: [{ text: "Broken Nested Anchor", link: "/api/#unknown" }],
            },
          ],
          sidebar: {},
        },
        tmpDocs
      )
    ).toThrow(/missing anchors: \/api\/#unknown/);

    // Verify configured top-level nav consolidates into 5 menus and exposes all 12 original targets in <= 2 clicks
    const configuredNav = portalConfig.themeConfig.nav;
    expect(configuredNav).toHaveLength(5);

    const clickDepthByTarget = new Map();
    const recordNavDepth = (items, depth) => {
      for (const item of items ?? []) {
        if (item.link) {
          const prev = clickDepthByTarget.get(item.link);
          if (prev === undefined || depth < prev) {
            clickDepthByTarget.set(item.link, depth);
          }
        }
        if (Array.isArray(item.items)) {
          recordNavDepth(item.items, depth + 1);
        }
      }
    };
    recordNavDepth(configuredNav, 1);

    expect(clickDepthByTarget.get("/")).toBe(1);
    expect(clickDepthByTarget.get("/demo/")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/subject-portal/")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/blog/")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/DOCUMENTATION_INDEX")).toBeLessThanOrEqual(
      2
    );
    expect(
      clickDepthByTarget.get("/kernel/CLINICAL_KERNEL_SPECIFICATION")
    ).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/ARCHITECTURE")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/CONTEXT")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/api/")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/schema/README")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/components/")).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.get("/adr/")).toBeLessThanOrEqual(2);
    expect(
      clickDepthByTarget.get("/cadence-clinical/feed.xml")
    ).toBeLessThanOrEqual(2);
    expect(clickDepthByTarget.has("/blog/index")).toBe(false);
    expect(clickDepthByTarget.has("/api/index")).toBe(false);
    expect(clickDepthByTarget.has("/adr/index")).toBe(false);
  });

  it("hoists hashed Content-Security-Policy <meta> before all <script> and <link> tags and removes trailing placeholders", () => {
    const inlineBody =
      "(() => { const saved = localStorage.getItem('vitepress-theme-appearance'); })();";
    const expectedDigest = crypto
      .createHash("sha256")
      .update(inlineBody, "utf8")
      .digest("base64");

    const vitepressSampleHtml = [
      "<!DOCTYPE html>",
      '<html lang="en-US" dir="ltr">',
      "  <head>",
      '    <meta charset="utf-8">',
      '    <meta name="viewport" content="width=device-width,initial-scale=1">',
      "    <title>Architecture | Cadence Clinical Portal</title>",
      '    <link rel="preload" href="/cadence-clinical/assets/style.abc123.css" as="style">',
      '    <script type="module" src="/cadence-clinical/assets/app.BhpmuQal.js"></script>',
      '    <link rel="modulepreload" href="/cadence-clinical/assets/chunks/framework.xyz.js">',
      `    <meta http-equiv="Content-Security-Policy" content="${buildPortalCspContent()}">`,
      `    <script id="check-dark-mode">${inlineBody}</script>`,
      "  </head>",
      '  <body><div id="app"></div></body>',
      "</html>",
    ].join("\n");

    const transformed = injectHashedPortalCsp(vitepressSampleHtml);
    const cspMatches = [
      ...transformed.matchAll(
        /<meta\b[^>]*\bhttp-equiv=["']Content-Security-Policy["'][^>]*>/gi
      ),
    ];
    expect(cspMatches).toHaveLength(1);

    const cspIndex = cspMatches[0].index;
    const firstScriptIndex = transformed.search(/<script\b/i);
    const firstLinkIndex = transformed.search(/<link\b/i);

    expect(cspIndex).toBeGreaterThan(0);
    expect(cspIndex).toBeLessThan(firstLinkIndex);
    expect(cspIndex).toBeLessThan(firstScriptIndex);
    expect(cspMatches[0][0]).toContain(`'sha256-${expectedDigest}'`);
    expect(cspMatches[0][0]).toContain("frame-src 'self'");
    expect(cspMatches[0][0]).not.toContain("'unsafe-inline' 'sha256-");
  });

  it("excludes Baseline, Historical, and superseded/pre-kernel ADRs from search while boosting Normative and Kernel docs", () => {
    const catalog = buildPortalSearchCatalog(indexPath, { docsDir, repoRoot });

    expect(
      catalog.shouldIndexPage("kernel/CLINICAL_KERNEL_SPECIFICATION.md")
    ).toBe(true);
    expect(catalog.shouldIndexPage("ARCHITECTURE.md")).toBe(true);
    expect(
      catalog.shouldIndexPage(
        "adr/2026-09-29-clinical-kernel-modular-monolith-architecture.md"
      )
    ).toBe(true);

    expect(
      catalog.shouldIndexPage("SDLC/03_API_Integration_Specification.md")
    ).toBe(false);
    expect(
      catalog.shouldIndexPage("SDLC/01_Product_Requirements_Document_PRD.md")
    ).toBe(false);
    expect(catalog.shouldIndexPage("migration/index.md")).toBe(false);
    expect(catalog.shouldIndexPage("PYTHON_REFERENCE_INVENTORY.md")).toBe(
      false
    );
    expect(
      catalog.shouldIndexPage(
        "architecture/repository-migration/MIGRATION_PLAN.md"
      )
    ).toBe(false);
    expect(
      catalog.shouldIndexPage("adr/2023-01-01-neo4j-graph-database.md")
    ).toBe(false);
    expect(
      catalog.shouldIndexPage(
        "adr/2026-07-22-gateway-authentication-propagation.md"
      )
    ).toBe(false);
    expect(
      catalog.shouldIndexPage(
        "adr/2026-10-06-published-form-version-registry-and-schema-hash-validation.md",
        null,
        "# ADR-2501\n\n- **Status:** Superseded by ADR-2622\n"
      )
    ).toBe(false);

    expect(
      catalog.getSearchBoostMultiplier(
        "kernel/CLINICAL_KERNEL_SPECIFICATION.md"
      )
    ).toBeGreaterThan(catalog.getSearchBoostMultiplier("CI.md"));
    expect(
      catalog.getSearchBoostMultiplier(
        "adr/2026-09-29-clinical-kernel-modular-monolith-architecture.md"
      )
    ).toBeGreaterThan(catalog.getSearchBoostMultiplier("CI.md"));
  });

  it("parses and compiles all 44 Mermaid diagrams across 22 portal pages cleanly and preserves inline code v-pre", async () => {
    const result = await validatePortalMermaidDiagrams(docsDir, {
      repoRoot,
      includeUnstagedRootDocs: true,
      silent: true,
    });

    // Includes the ADR supersession graph in docs/adr/README.md (generate-adr-register.mjs, #6391) and README.md diagrams.
    expect(result.pagesWithMermaid).toBe(22);
    expect(result.diagramCount).toBe(44);

    const dataLifecycleMd = fs.readFileSync(
      path.join(docsDir, "DATA_LIFECYCLE.md"),
      "utf-8"
    );
    const dataLifecycleBlocks = extractMermaidBlocks(
      dataLifecycleMd,
      "docs/DATA_LIFECYCLE.md"
    );
    expect(dataLifecycleBlocks.length).toBe(3);

    const md = await createMarkdownRenderer(docsDir);
    md.use(mermaidFencePlugin);
    md.use(dualHeadingAnchorsPlugin);
    const ciSnippetHtml = md.render(
      "Workflow expression `${{ steps.cadence-cli-cache.outputs.cache-hit }}`.\n",
      { relativePath: "CI.md" }
    );
    expect(ciSnippetHtml).toContain("<code v-pre");

    const dataLifecycleHtml = md.render(dataLifecycleMd, {
      relativePath: "DATA_LIFECYCLE.md",
    });
    expect(dataLifecycleHtml).toContain(
      'class="mermaid-node mermaid-node--error"'
    );
    expect(dataLifecycleHtml).toContain(
      'class="mermaid-node mermaid-node--success"'
    );
    expect(dataLifecycleHtml).toContain(
      'class="mermaid-node mermaid-node--indigo"'
    );
  }, 30000);

  it("rejects invalid Mermaid syntax in staged root docs and docs pages with exact file and line numbers", async () => {
    const tmpDocs = makeTempWorkspace();
    fs.writeFileSync(
      path.join(tmpDocs, "ARCHITECTURE.md"),
      [
        "# Architecture",
        "",
        "```mermaid",
        "sequenceDiagram",
        "    S-->>C: stale; 403",
        "```",
        "",
      ].join("\n")
    );
    fs.writeFileSync(
      path.join(tmpDocs, "workflow.md"),
      [
        "# Workflow",
        "",
        "```mermaid",
        "graph TD",
        "    A -->|POST /api/protocols/{id}/amend| B",
        "```",
        "",
      ].join("\n")
    );

    await expect(
      validatePortalMermaidDiagrams(tmpDocs, { repoRoot, silent: true })
    ).rejects.toThrow(/ARCHITECTURE\.md:3[\s\S]*docs\/workflow\.md:3/);
  }, 30000);

  it("compiles all 7 supported Mermaid grammars to static accessible SVGs without inline hex colors and rejects unsupported grammars", () => {
    const samples = [
      {
        name: "flowchart",
        code: "flowchart TD\n  subgraph Core[Clinical Kernel]\n    A[Command] --> B[(PostgreSQL)]\n  end\n  style A fill:#fee2e2,stroke:#b91c1c",
        expectedClass: "mermaid-svg--flowchart",
      },
      {
        name: "graph",
        code: "graph LR\n  Start((Init)) --> Check{Valid?}\n  Check -->|Yes| Done([Published])",
        expectedClass: "mermaid-svg--flowchart",
      },
      {
        name: "sequenceDiagram",
        code: "sequenceDiagram\n  participant C as Web Client\n  participant K as Kernel API\n  C->>K: POST /api/commands\n  K-->>C: 200 OK&#59; revision 2",
        expectedClass: "mermaid-svg--sequence",
      },
      {
        name: "stateDiagram-v2",
        code: "stateDiagram-v2\n  [*] --> Draft\n  Draft --> Approved: Sign\n  Approved --> [*]",
        expectedClass: "mermaid-svg--state",
      },
      {
        name: "classDiagram",
        code: 'classDiagram\n  class Study {\n    +UUID id\n    +String code\n  }\n  class Site {\n    +UUID id\n  }\n  Study "1" --> "*" Site : hosts',
        expectedClass: "mermaid-svg--class",
      },
      {
        name: "gantt",
        code: "gantt\n  title Implementation Schedule\n  dateFormat YYYY-MM-DD\n  section Kernel\n  Schema Freeze :active, k1, 2026-10-01, 14d\n  Audit Chain :k2, after k1, 10d",
        expectedClass: "mermaid-svg--gantt",
      },
      {
        name: "erDiagram",
        code: 'erDiagram\n  STUDY ||--o{ SITE : "contains"\n  STUDY {\n    uuid id\n    string protocol_code\n  }',
        expectedClass: "mermaid-svg--er",
      },
    ];

    for (const sample of samples) {
      const svg = compileMermaidToSvg(sample.code, {
        sourceId: `${sample.name}.md`,
        diagramIndex: 1,
      });
      expect(svg).toContain('role="img"');
      expect(svg).toContain('aria-label="');
      expect(svg).toContain("<title>");
      expect(svg).toContain(sample.expectedClass);
      expect(svg).not.toMatch(/\b(?:fill|stroke|color|stop-color)\s*=\s*"#/i);
      if (sample.name === "sequenceDiagram") {
        expect(svg).not.toContain(">K-<");
        expect(svg).toContain("200 OK; revision 2");
        expect(svg).toContain(
          'aria-label="Sequence diagram: Web Client, Kernel API"'
        );
      }
    }

    expect(() =>
      compileMermaidToSvg('pie title Enrollment\n  "Active" : 42\n')
    ).toThrow(/Unsupported or malformed Mermaid diagram header/i);
  });

  it("compiles real portal diagrams across all 7 grammars and safely preserves out-of-range numeric entities as literal text", () => {
    const architectureMd = fs.readFileSync(
      path.join(repoRoot, "ARCHITECTURE.md"),
      "utf-8"
    );
    const archBlocks = extractMermaidBlocks(architectureMd, "ARCHITECTURE.md");
    expect(archBlocks).toHaveLength(2);

    const archFlowSvg = compileMermaidToSvg(archBlocks[0].code);
    expect(archFlowSvg).toContain('role="img"');
    expect(archFlowSvg).toContain("mermaid-svg--flowchart");
    expect(archFlowSvg).toContain("Applications (Cadence.Modules.*)");

    const archSeqSvg = compileMermaidToSvg(archBlocks[1].code);
    expect(archSeqSvg).toContain("mermaid-svg--sequence");
    expect(archSeqSvg).toContain("stale; 403 if role not allowed");
    expect(archSeqSvg).toContain(">Service<");
    expect(archSeqSvg).not.toContain(">S-<");
    expect(archSeqSvg).not.toContain("#59;");

    const lifecycleBlocks = extractMermaidBlocks(
      fs.readFileSync(path.join(docsDir, "DATA_LIFECYCLE.md"), "utf-8"),
      "docs/DATA_LIFECYCLE.md"
    );
    const redactSvg = compileMermaidToSvg(lifecycleBlocks[0].code);
    expect(redactSvg).toContain("mermaid-node--error");
    expect(redactSvg).toContain("mermaid-node--success");
    expect(redactSvg).toContain("mermaid-node--indigo");
    expect(redactSvg).not.toMatch(
      /\b(?:fill|stroke|color|stop-color)\s*=\s*"#/i
    );

    const fpsBlocks = extractMermaidBlocks(
      fs.readFileSync(
        path.join(docsDir, "FUNCTIONAL_PRODUCT_SPECIFICATION.md"),
        "utf-8"
      ),
      "docs/FUNCTIONAL_PRODUCT_SPECIFICATION.md"
    );
    const stateSvg = compileMermaidToSvg(fpsBlocks[0].code);
    expect(stateSvg).toContain("mermaid-svg--state");
    expect(stateSvg).toContain("mermaid-state-start");
    expect(stateSvg).toContain("mermaid-state-end-outer");

    const tddBlocks = extractMermaidBlocks(
      fs.readFileSync(
        path.join(docsDir, "SDLC", "02_Technical_Design_Document_TDD.md"),
        "utf-8"
      ),
      "docs/SDLC/02_Technical_Design_Document_TDD.md"
    );
    const classBlock = tddBlocks.find((b) =>
      b.code.trimStart().startsWith("classDiagram")
    );
    const classSvg = compileMermaidToSvg(classBlock.code);
    expect(classSvg).toContain("mermaid-svg--class");
    expect(classSvg).toContain("HAS_VERSION");
    expect(classSvg).toContain("PREVIOUS_VERSION");

    const roadmapBlocks = extractMermaidBlocks(
      fs.readFileSync(
        path.join(docsDir, "SDLC", "08_Implementation_Roadmap.md"),
        "utf-8"
      ),
      "docs/SDLC/08_Implementation_Roadmap.md"
    );
    const ganttSvg = compileMermaidToSvg(roadmapBlocks[0].code);
    expect(ganttSvg).toContain("mermaid-svg--gantt");
    expect(ganttSvg).toContain("mermaid-gantt-bar--active");
    expect(ganttSvg).toContain("Cadence Clinical Enterprise Delivery Waves");

    const topologyBlocks = extractMermaidBlocks(
      fs.readFileSync(
        path.join(docsDir, "migration", "SYSTEM_TOPOLOGY_AUDIT.md"),
        "utf-8"
      ),
      "docs/migration/SYSTEM_TOPOLOGY_AUDIT.md"
    );
    const erBlock = topologyBlocks.find((b) =>
      b.code.trimStart().startsWith("erDiagram")
    );
    const erSvg = compileMermaidToSvg(erBlock.code);
    expect(erSvg).toContain("mermaid-svg--er");
    expect(erSvg).toContain("mermaid-er-marker");
    expect(erSvg).toContain("POSTGRES_EDC");

    // Out-of-range, surrogate, and control numeric entities must never throw RangeError
    const outOfRangeSvg = compileMermaidToSvg(
      "sequenceDiagram\n  participant A as Client\n  participant B as Gateway\n  A->>B: Payload #9999999; surrogate #55296; ctrl #0; hex &#x110000; ok#59;done"
    );
    expect(outOfRangeSvg).toContain("#9999999;");
    expect(outOfRangeSvg).toContain("#55296;");
    expect(outOfRangeSvg).toContain("#0;");
    expect(outOfRangeSvg).toContain("&amp;#x110000;");
    expect(outOfRangeSvg).toContain("ok;done");
  });

  it("preserves out-of-range, surrogate, control, and noncharacter numeric entities as literal text without throwing RangeError", async () => {
    const outOfRangeDec = `#${0x110000};`;
    const overflowDec = `#${"9".repeat(24)};`;
    const loneSurrogateDec = `#${0xd800};`;
    const xmlNonCharDec = `#${0xffff};`;
    const controlDec = `#${0x1f};`;
    const c1ControlDec = `#${0x80};`;
    const outOfRangeHex = "&#x110000;";
    const maxValidScalar = `#${0x10ffff};`;

    expect(decodeMermaidEntities("stale#59; 403")).toBe("stale; 403");
    expect(decodeMermaidEntities("stale&#59; 403")).toBe("stale; 403");
    expect(decodeMermaidEntities("stale&#x3B; 403")).toBe("stale; 403");
    expect(decodeMermaidEntities(maxValidScalar)).toBe(
      String.fromCodePoint(0x10ffff)
    );

    for (const invalidEntity of [
      outOfRangeDec,
      overflowDec,
      loneSurrogateDec,
      xmlNonCharDec,
      controlDec,
      c1ControlDec,
      outOfRangeHex,
    ]) {
      expect(decodeMermaidEntities(`Ref ${invalidEntity}`)).toBe(
        `Ref ${invalidEntity}`
      );
    }

    const flowchartSource = [
      "flowchart LR",
      `  A["Item ${outOfRangeDec} / ${overflowDec}"] -->|${loneSurrogateDec}| B["HTML ${outOfRangeHex} & ${xmlNonCharDec}"]`,
    ].join("\n");
    expect(() => validateMermaidSyntax(flowchartSource)).not.toThrow();
    const flowSvg = compileMermaidToSvg(flowchartSource);
    expect(flowSvg).toContain(`Item ${outOfRangeDec} / ${overflowDec}`);
    expect(flowSvg).toContain(`>${loneSurrogateDec}<`);
    expect(flowSvg).toContain(`&amp;#x110000; &amp; ${xmlNonCharDec}`);

    const sequenceSource = [
      "sequenceDiagram",
      `  Client->>Server: Retry ${outOfRangeDec} after 429#59; backoff`,
    ].join("\n");
    expect(() => validateMermaidSyntax(sequenceSource)).not.toThrow();
    const seqSvg = compileMermaidToSvg(sequenceSource);
    expect(seqSvg).toContain(`Retry ${outOfRangeDec} after 429; backoff`);

    const md = await createMarkdownRenderer(docsDir);
    md.use(mermaidFencePlugin);
    const renderedFence = md.render(
      ["```mermaid", flowchartSource, "```"].join("\n"),
      { relativePath: "sample.md" }
    );
    expect(renderedFence).toContain('<div class="mermaid" v-pre><svg ');
    expect(renderedFence).toContain(`Item ${outOfRangeDec}`);
  });
});
