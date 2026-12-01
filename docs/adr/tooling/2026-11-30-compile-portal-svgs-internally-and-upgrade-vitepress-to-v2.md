# ADR-TOOLING-20261130-compile-portal-svgs-internally-and-upgrade-vitepress-to-v2: Compile portal SVGs internally and upgrade VitePress to v2

- **ID:** ADR-TOOLING-20261130-compile-portal-svgs-internally-and-upgrade-vitepress-to-v2
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** ADR-2383
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** tests/Cadence.UnitTests/Packages/BuildDocsScriptTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The Cadence Clinical documentation portal previously deferred all 41 static architecture, sequence, state, class, Gantt, and entity-relationship diagrams to client-side `mermaid` rendering via `docs/.vitepress/theme/index.js`, emitting 5,137.62 KiB across 57 runtime chunks and requiring a JSDOM-backed `mermaid.parse()` pass during `pnpm docs:build` despite the build-time intent of [ADR-2383](../2026-08-17-interactive-mermaid-diagrams-and-zoom-pan-controls.md). At the same time, pinning `vitepress@^1.6.4` forced a `"vitepress>vite": "^6.4.6"` workspace override alongside `esbuild` native binaries and unused `@docsearch/*`, `@algolia/*`, and `preact` packages, splitting the frontend toolchain across duplicate Vite majors contrary to [ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md) (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- **Zero Runtime Diagram Bundle & Instant Theme Recoloring:** Portal pages must emit crisp, accessible `<svg role="img">` markup at Markdown compile time with zero client-side Mermaid chunks, recoloring automatically across light and dark modes via `packages/ui/tokens.css` custom properties while preserving `+`, `-`, and `↺` pan/zoom controls.
- **Fail-Closed Build-Time Syntax Validation:** `scripts/build-docs.js` must validate all seven diagram grammars used in the portal (`flowchart`, `graph`, `sequenceDiagram`, `stateDiagram-v2`, `classDiagram`, `gantt`, and `erDiagram`) and fail closed with exact `file:line` diagnostics without JSDOM globals.
- **Single Vite 8 & `@vitejs/plugin-vue` Cohort:** Portal and application builds must share the single Rolldown-backed `vite` and `@vitejs/plugin-vue` catalog versions in `pnpm-workspace.yaml` with zero `esbuild`, `@algolia/*`, `@docsearch/*`, or `preact` lockfile entries (PRD-SYS-001).
- **Strict CSP, WCAG 2.2 AA & Responsive Navbar Parity:** Static SVGs must contain zero inline event handlers, external URLs, raw hex literals, or Unicode emojis, and the upgraded VitePress v2 theme must preserve the flat 5-item `.VPNavBarMenu` layout across `375px` to `1920px` viewports.

## 3. Options Considered

### Option 1: Internal Zero-Dependency Build-Time SVG Compiler and VitePress v2 Upgrade (Selected)

- **Overview:** Remove `mermaid` and `vitepress-plugin-mermaid` from `package.json`, add a zero-dependency compiler and validator in `docs/.vitepress/mermaidCompiler.mjs` covering the seven portal grammars, emit static `<svg role="img">` markup inside `mermaidFencePlugin` (`docs/.vitepress/repoLinks.mjs`) styled via semantic `--mermaid-*` tokens mapped to `packages/ui/tokens.css`, retain `enhanceDiagramContainer` zoom/pan/reset controls in `docs/.vitepress/theme/index.js`, upgrade `vitepress` to `2.0.0-alpha.21`, stub unused `@docsearch/*` packages in `pnpm-workspace.yaml`, remove `"vitepress>vite"` and `esbuild`, and alias `VPNavMenu.vue` (`docs/.vitepress/theme/components/VPNavMenu.vue`) so top-level navbar items remain direct `.VPNavBarMenu` children.
- **Pros:**
  - Eliminates 5,137.62 KiB of client-side Mermaid chunks and JSDOM parser overhead while recoloring diagrams instantaneously through CSS custom properties.
  - Unifies `docs/.vitepress`, `apps/web`, `apps/subject-portal`, and `packages/ui` on one `vite@^8.3.8` and `@vitejs/plugin-vue@^6.0.11` catalog resolution without `esbuild` or Algolia DocSearch packages.
  - Satisfies PRD-SYS-001, offline Content-Security-Policy gates, and WCAG 2.2 Level AA contrast and landmark checks in both light and dark modes.
- **Cons:**
  - Scopes diagram compilation intentionally to the seven Mermaid grammars used in the Cadence Clinical portal.

### Option 2: Retain `mermaid` via Headless Browser Pre-Rendering on VitePress v1

- **Overview:** Keep `mermaid` and `vitepress@^1.6.4` in `package.json` and launch headless Chromium during `pnpm docs:build` to rasterize or serialize light and dark SVGs per diagram.
- **Pros:**
  - Accepts arbitrary upstream Mermaid diagram plugins without maintaining an internal parser.
- **Cons:**
  - Retains hundreds of transitive packages, `esbuild` binaries, and the Vite 6 vs. Vite 8 catalog split, slows CI documentation builds with browser startup per build, and complicates dual-theme CSS token synchronization.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Compiling the seven portal diagram grammars internally into token-driven static SVGs and upgrading VitePress to `2.0.0-alpha.21` removes the entire runtime diagram payload, eliminates the Vite/esbuild/DocSearch dependency splits, preserves interactive zoom/pan controls and responsive navigation contracts, and satisfies PRD-SYS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Portal builds emit static, searchable, CSP-clean `<svg role="img">` diagrams with zero Mermaid JavaScript chunks, theme toggles recolor diagrams via CSS tokens without DOM re-rendering, and `pnpm-lock.yaml` resolves a single Vite 8 toolchain across the monorepo.
- **Negative Impact / Technical Debt:** Diagram types outside the seven supported portal grammars require extending `docs/.vitepress/mermaidCompiler.mjs` if introduced in future documentation.
- **Mitigation Strategy:** Fail-closed header and grammar validation in `scripts/build-docs.js`, unit coverage in `docs/.vitepress/navigation.test.mjs` and `BuildDocsScriptTests`, and post-build verification via `check public-bundle` and `pnpm docs:test:a11y`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `package.json`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `docs/.vitepress/mermaidCompiler.mjs`, `docs/.vitepress/repoLinks.mjs`, `docs/.vitepress/config.mjs`, `docs/.vitepress/theme/index.js`, `docs/.vitepress/theme/custom.css`, `docs/.vitepress/theme/components/` (`VPNavMenu.vue`, `VPContent.vue`, `VPSidebarItem.vue`, `VPNavBarSearchButton.vue`), `docs/.vitepress/navigation.test.mjs`, and `scripts/build-docs.js`.
- **Verification Plan:** Verified via `pnpm install --frozen-lockfile`, `pnpm exec vitest run --config vitest.config.mjs`, `pnpm portal:build`, `node scripts/run-cli.js check dependencies`, `node scripts/run-cli.js check public-bundle`, `node scripts/run-cli.js check adrs`, `dotnet test` (`BuildDocsScriptTests` and `ContainerImagePinTests`), and `pnpm docs:test:a11y`.
