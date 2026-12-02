---
version: alpha
name: Cadence Clinical
description: A high-density staff workbench and a calm mobile-first participant portal.
colors:
  primary: "#1E293B"
  workspace:
    surface: "#FFFFFF"
    canvas: "#F8FAFC"
    header: "#F1F5F9"
    ink: "#0F172A"
    secondaryInk: "#475569"
  product:
    blueprint: "#4338CA"
    folio: "#1D4ED8"
    atlas: "#0F766E"
    beacon: "#047857"
    assure: "#854D0E"
  evidence:
    proposal: "#6D28D9"
    proposalSurface: "#F5F3FF"
typography:
  clinical-body:
    fontFamily: Inter
    fontSize: 15px
    lineHeight: 1.5
  clinical-table:
    fontFamily: Inter
    fontSize: 14px
    lineHeight: 1.5
  clinical-label:
    fontFamily: Inter
    fontSize: 13px
    fontWeight: 600
  participant-body:
    fontFamily: Inter
    fontSize: 16px
    lineHeight: 1.5
  participant-heading:
    fontFamily: Inter
    fontSize: 24px
    fontWeight: 800
rounded:
  control: 6px
  workspacePanel: 8px
  participantPanel: 12px
spacing:
  clinical:
    cell: 8px
    region: 16px
    page: 32px
  participant:
    control: 16px
    page: 24px
    touchTarget: 48px
components:
  core-chrome:
    backgroundColor: "{colors.primary}"
    textColor: "{colors.workspace.surface}"
  workspace-canvas:
    backgroundColor: "{colors.workspace.canvas}"
    textColor: "{colors.workspace.ink}"
    typography: "{typography.clinical-body}"
    padding: "{spacing.clinical.page}"
  clinical-grid-header:
    backgroundColor: "{colors.workspace.header}"
    textColor: "{colors.workspace.secondaryInk}"
    typography: "{typography.clinical-label}"
  clinical-grid-cell:
    backgroundColor: "{colors.workspace.surface}"
    textColor: "{colors.workspace.ink}"
    typography: "{typography.clinical-table}"
    padding: "{spacing.clinical.cell}"
  workspace-drawer:
    backgroundColor: "{colors.workspace.surface}"
    textColor: "{colors.workspace.ink}"
    rounded: "{rounded.workspacePanel}"
    padding: "{spacing.clinical.region}"
  blueprint-action:
    backgroundColor: "{colors.product.blueprint}"
    textColor: "{colors.workspace.surface}"
    rounded: "{rounded.control}"
  folio-action:
    backgroundColor: "{colors.product.folio}"
    textColor: "{colors.workspace.surface}"
    rounded: "{rounded.control}"
  atlas-action:
    backgroundColor: "{colors.product.atlas}"
    textColor: "{colors.workspace.surface}"
    rounded: "{rounded.control}"
  assure-action:
    backgroundColor: "{colors.product.assure}"
    textColor: "{colors.workspace.surface}"
    rounded: "{rounded.control}"
  participant-canvas:
    backgroundColor: "{colors.workspace.canvas}"
    textColor: "{colors.workspace.ink}"
    typography: "{typography.participant-body}"
    padding: "{spacing.participant.page}"
  participant-panel:
    backgroundColor: "{colors.workspace.surface}"
    textColor: "{colors.workspace.ink}"
    typography: "{typography.participant-heading}"
    rounded: "{rounded.participantPanel}"
    padding: "{spacing.participant.control}"
  beacon-action:
    backgroundColor: "{colors.product.beacon}"
    textColor: "{colors.workspace.surface}"
    typography: "{typography.participant-body}"
    rounded: "{rounded.control}"
    height: "{spacing.participant.touchTarget}"
  ai-proposal:
    backgroundColor: "{colors.evidence.proposalSurface}"
    textColor: "{colors.evidence.proposal}"
    rounded: "{rounded.workspacePanel}"
    padding: "{spacing.clinical.region}"
---

## Overview

Cadence Core anchors the identity in Charcoal. Cadence Workspace uses crisp neutral surfaces and the active product accent. Semantic product accents identify the current product at navigation and primary action points. The [product matrix](docs/product-matrix.md) defines ownership and delivery scope.

The **High-Density Clinical Workbench** serves staff in the Vue + Vite Workspace. Keep study and site context visible alongside clinical tables and review queues. The **Calm Mobile-First Participant Portal** serves participants through the physically isolated Cadence Beacon Portal. Give each screen a clear next action, comfortable spacing, and plain-language feedback.

## Colors

| Identity          | Color                                                             | Application                                       |
| ----------------- | ----------------------------------------------------------------- | ------------------------------------------------- |
| Cadence Core      | Charcoal `#1E293B`                                                | Platform identity and dark chrome with white text |
| Cadence Workspace | White, cool off-white, slate ink                                  | Shared surfaces, hierarchy, and secondary labels  |
| Cadence Blueprint | Indigo `#4338CA`                                                  | Protocol and study design                         |
| Cadence Folio     | Cobalt `#1D4ED8`                                                  | Electronic data capture                           |
| Cadence Atlas     | Teal `#0F766E`                                                    | Site operations, monitoring, and eTMF             |
| Cadence Beacon    | Emerald `#047857`                                                 | Consent, participant portal, and eCOA             |
| Cadence Assure    | Slate-Gold with gold `#854D0E` on the shared slate neutral system | Quality, CAPA, and inspection readiness           |

Amber for Cadence Allocate, Crimson for Cadence Vigil, and Violet for Cadence Lens are reserved. The Tier 3 UI contract freeze applies until Tier 1 reaches external pilot readiness. Delivery velocity is 85% Tier 1, 15% Tier 2, and 0% Tier 3.

Pair the product accent with white for filled actions or use it as foreground on white. Keep approval, warning, error, and other state colors independent of product identity. The existing AI violet pair identifies authored proposals, a distinct semantic role from the reserved Cadence Lens accent. Express state in words and use color as reinforcement.

[Shared CSS tokens](packages/ui/tokens.css) supply the exact light-mode color values in this contract. Existing dark and automatic themes use their semantic CSS pairs. Check contrast in the rendered theme and each interactive state.

## Typography

Both densities use Inter and the shared system sans fallback stack. Clinical body text uses 15 px, clinical rows use 14 px, and labels use 13 px. Participant reading text uses 16 px with 1.5 line height. The participant heading uses the current portal brand-title size and weight of 24 px and 800. Preserve participant language preferences, legibility at zoom, and natural line wraps in translated text.

Use `font-variant-numeric: tabular-nums` for clinical grids, including counts, measurements, and dated records with aligned numbers. Align comparable values with their units and identify measurement units in column headings or values.

## Layout

Use the 8 px, 16 px, and 32 px shared spacing scale for clinical cells, regions, and the workspace page. Preserve the current 52 px shell header and 88 px sticky-scroll clearance where the Workspace shell applies. Keep row identity, column headers, filters, and selection state available while reviewing data. Provide a keyboard-accessible universal search entry point with `Cmd+K` on macOS and `Ctrl+K` elsewhere.

Start Beacon with a single reading column and 24 px page spacing where the viewport allows. Use 16 px control spacing and a 48 px minimum touch target. Respect device safe areas and keep the primary action and error feedback visible with the on-screen keyboard open. Show whether a submission is saved on the device, queued for sync, or confirmed by the server.

The [staff stylesheet](apps/web/src/style.css) and [participant stylesheet](apps/subject-portal/src/style.css) import the shared tokens and [responsive styles](packages/ui/responsive.css). Shared responsive breakpoints are 576, 768, 1024, and 1280 px. Verify focus and reading order across viewport changes.

## Elevation & Depth

Use the page and surface neutral values to establish hierarchy. Use `--shadow-sm` for a standalone raised surface and the shared directional `--shadow-drawer-right` for slide-over drawers. Reserve stronger elevation for dialogs that interrupt a workflow. Keep hover, selected, and focused states distinguishable with a visible focus indicator and accessible state text where applicable.

## Shapes

Use the shared 6 px radius for controls, 8 px for workbench panels, and 12 px for standalone participant panels. A clinical grid uses a contiguous surface with row separators and aligned columns. Group content with spacing, headings, and surface tone.

## Components

- **Workspace shell and search** keep study and site scope visible and offer authorized results with human-readable names and entity types.
- **Clinical tables** support keyboard entry, durable sort and filter state, readable empty and error states, and a consistent row identity. Use the universal Subject, Site, and Protocol slide-overs for context and restore focus to the triggering control when a drawer closes.
- **Beacon consent and eCOA** guide participants through language selection, comprehension checks, signature, amendment re-consent, and submissions. Show version, confirmation, and sync state in plain language. Carry inputs through recoverable connection interruptions.
- **Part 11 signature** displays the record, version, signing meaning, and authenticated signer at confirmation. Show the signer, date and time, and signing meaning in the resulting record. Present unavailable signing as a clear state with its reason when the caller is authorized to see it.
- **Governed AI proposal** labels AI-authored material, displays verifiable source citations and a proposed change preview, and gives an authorized human explicit approval or rejection controls. Clinical changes require recorded human sign-off before application.

## Do's and Don'ts

- Use human-readable study, site, participant, and protocol labels. Keep raw UUIDs, SQL, and internal service names out of the UI.
- Give states readable labels. Omit decorative pill badges, redundant status dots, and nested card borders.
- Apply `tabular-nums` to clinical data grids and keep units and precision consistent within each column.
- Meet WCAG 2.2 AA in every view, theme, and interactive state. Require at least 4.5:1 contrast for every text size and every foreground and background pair that conveys meaning. Verify keyboard access and visible focus with real content.
- Keep treatment assignments behind the Cadence Allocate blinding boundary. Exclude them from Folio, Atlas, and Workspace screens, search, slide-overs, exports, and AI citations.
