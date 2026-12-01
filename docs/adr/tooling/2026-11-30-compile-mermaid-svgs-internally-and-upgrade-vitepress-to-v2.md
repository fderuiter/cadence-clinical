# ADR-TOOLING-20261130-compile-mermaid-svgs-internally-and-upgrade-vitepress-to-v2: Compile Mermaid SVGs Internally and Upgrade VitePress to v2

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The Cadence Clinical documentation portal (`docs/.vitepress/`) previously relied on `mermaid` (`^11.12.2`) and `vitepress-plugin-mermaid` (`^2.0.17`) for client-side diagram hydration and JSDOM-based syntax validation, alongside VitePress `1.6.4` pinned to Vite 6 via a `"vitepress>vite": "^6.4.6"` workspace override while the clinical applications (`apps/web`, `apps/subject-portal`, `packages/ui`) already ran on Vite 8 (`8.0.3`+).

This split introduced several operational and security liabilities under system maintainability and portal integrity requirements (`PRD-SYS-001`):

1. **Client-side diagram runtime weight and layout shift:** Shipping `mermaid`, `cytoscape`, `dagre`, `elkjs`, and `katex` into `docs/.vitepress/dist/assets/chunks/` required `chunkSizeWarningLimit: 2500`, deferred SVG creation to `requestIdleCallback`, and re-rendered diagrams on dark-mode toggles ([ADR-2383](../2026-08-17-interactive-mermaid-diagrams-and-zoom-pan-controls.md)).
2. **Split Vite / Vue plugin graph:** Keeping VitePress on v1 forced dual `vite` (`6.x` and `8.x`), `@vitejs/plugin-vue`, and `esbuild` subtrees in `pnpm-lock.yaml`, working against workspace catalog alignment ([ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md)).
3. **Unneeded Algolia DocSearch transitive dependencies:** VitePress v2 pulls `@docsearch/js`, `@docsearch/css`, `@docsearch/sidepanel-js`, `@algolia/*`, and `preact` even when `themeConfig.search.provider` is `"local"`.
4. **Navbar overflow behavior in VitePress v2:** VitePress `2.0.0-alpha.21` replaces flat `.VPNavBarMenu` anchors/flyouts with `useNavOverflow` (`<ul><li>` items collapsed into a `More` button on tablet widths), breaking keyboard-accessible top-level menu parity across `768px` to `1920px`.

## 2. Decision Drivers & Constraints

- **Driver 1 (Zero-runtime static SVG diagrams):** Compile all 41 portal diagrams across the 7 active grammars (`flowchart`, `graph`, `sequenceDiagram`, `stateDiagram-v2`, `classDiagram`, `gantt`, `erDiagram`) at Markdown build time with zero browser Mermaid runtime chunks (`PRD-SYS-001`).
- **Driver 2 (WCAG 2.2 AA & token-driven theming):** Every SVG must expose `role="img"` and `aria-labelledby`, enforce a `12px` minimum font size, and bind all fills, strokes, and node `style` directives to shared CSS custom properties (`packages/ui/tokens.css` and `docs/.vitepress/theme/custom.css`) so light/dark mode switches recolor via CSS cascade alone without DOM re-rendering.
- **Driver 3 (Unified Vite 8 lockfile & minimal dependency surface):** Resolve a single `vite` and `@vitejs/plugin-vue` version across the workspace with zero `mermaid`, `vitepress-plugin-mermaid`, `esbuild`, `@algolia/*`, `@docsearch/*`, or `preact` packages in `pnpm-lock.yaml`.
- **Driver 4 (Fail-closed build-time validation & CSP compliance):** Preserve exact `[MERMAID SYNTAX] <file>:<line> - <message>` diagnostics in `scripts/build-docs.js` and strict Content Security Policy compatibility (no inline event handlers or external URLs).

## 3. Options Considered

### Option 1: Internal Zero-Dependency Build-Time SVG Compiler and VitePress v2 Upgrade (Selected)

- **Overview:** Replace `mermaid` and `vitepress-plugin-mermaid` with an internal zero-dependency ESM compiler (`docs/.vitepress/mermaidCompiler.mjs`) invoked by `mermaidFencePlugin` and `scripts/build-docs.js`; upgrade `vitepress` to `2.0.0-alpha.21` on the shared Vite 8 graph; stub unused `@docsearch/*` packages via `pnpm-workspace.yaml` `overrides` (`"-"`); and alias `VPNavMenu.vue` to preserve flat `.VPNavBarMenu` items across `768px`–`1920px`.
- **Pros:**
  - Eliminates multi-megabyte client Mermaid/Cytoscape/ELK/KaTeX bundles and removes `chunkSizeWarningLimit: 2500`.
  - Unifies the entire monorepo onto a single `vite` (`8.x`) and `@vitejs/plugin-vue` (`6.x`) resolution without `esbuild`.
  - Achieves instant zero-CLS diagram rendering and pure-CSS light/dark recoloring while retaining `+`, `-`, and `↺` zoom/reset controls.
  - Satisfies `PRD-SYS-001` deterministic build-time verification in under a second without JSDOM.
- **Cons:**
  - Diagrams outside the 7 supported grammars require extending `docs/.vitepress/mermaidCompiler.mjs` if introduced in the future.

### Option 2: Pre-render Diagrams via Headless Chromium (`@mermaid-js/mermaid-cli`) at Build Time

- **Overview:** Keep `mermaid` as a build-time dependency and spawn headless Chromium during `pnpm portal:build` to rasterize or extract SVGs.
- **Pros:**
  - Supports upstream Mermaid syntax additions automatically.
- **Cons:**
  - Retains heavy `mermaid` + `cytoscape` + `katex` transitive packages in `pnpm-lock.yaml`.
  - Emits hardcoded inline hex styles that violate shared token harmonization and require dual SVG emission or JS mutation for dark mode.
  - Adds multi-second browser startup overhead to `scripts/build-docs.js` and unit tests.

### Option 3: Stay on VitePress 1.6.4 with Client-Side `mermaid` Lazy Loading

- **Overview:** Retain VitePress v1, `"vitepress>vite": "^6.4.6"`, and client-side `mermaid.render`.
- **Pros:**
  - Zero migration effort.
- **Cons:**
  - Perpetuates dual Vite 6 / Vite 8 + `esbuild` lockfile split and multi-megabyte client diagram chunks.

## 4. Decision Outcome

- **Chosen Option:** Option 1 (Internal Zero-Dependency Build-Time SVG Compiler and VitePress v2 Upgrade).
- **Justification:** Option 1 simultaneously removes the largest client-side bundle liability in the documentation portal, eliminates the Vite 6 / `esbuild` lockfile split, strips unused Algolia/DocSearch/Preact transitive packages, and guarantees WCAG 2.2 AA token-driven SVG rendering aligned with `packages/ui/tokens.css` (`PRD-SYS-001`).

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - All 20 diagram-bearing portal pages render static `<svg role="img">` markup inside `<div class="mermaid" v-pre>` immediately on initial HTML load with interactive `+`, `-`, and `↺` zoom controls.
  - Light/dark theme toggles recolor diagrams instantaneously through `--mermaid-*` CSS variables mapped to `--color-*` tokens without re-parsing diagram source.
  - `pnpm-lock.yaml` resolves one `vite` and `@vitejs/plugin-vue` version and zero `mermaid`, `vitepress-plugin-mermaid`, `esbuild`, `@docsearch/*`, `@algolia/*`, or `preact` packages.
- **Negative Impact / Technical Debt:**
  - Only the 7 documented Mermaid grammars (`flowchart`, `graph`, `sequenceDiagram`, `stateDiagram-v2`, `classDiagram`, `gantt`, `erDiagram`) are supported by the internal compiler.
- **Mitigation Strategy:**
  - `validatePortalMermaidDiagrams` fails closed with exact `file:line` diagnostics on unsupported diagram keywords or malformed syntax during `pnpm portal:build` and pre-commit checks.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `docs/.vitepress/mermaidCompiler.mjs`, `docs/.vitepress/repoLinks.mjs`, `docs/.vitepress/config.mjs`
  - `docs/.vitepress/theme/index.js`, `docs/.vitepress/theme/custom.css`, `docs/.vitepress/theme/components/VPNavMenu.vue`, `VPContent.vue`, `VPSidebarItem.vue`
  - `scripts/build-docs.js`, `package.json`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`
- **Verification Plan:**
  - `pnpm exec vitest run --config vitest.config.mjs` verifying all 41 portal diagrams, all 7 grammars, and `file:line` syntax failure diagnostics in `docs/.vitepress/navigation.test.mjs`.
  - `dotnet test` passing `BuildDocsScriptTests`, `ContainerImagePinTests`, and `Cadence.ArchitectureTests`.
  - `pnpm portal:build`, `node scripts/run-cli.js check public-bundle`, `node scripts/run-cli.js check dependencies`, and `pnpm docs:test:a11y` passing with zero Mermaid chunks, zero CSP issues, and zero WCAG 2.2 AA violations.
