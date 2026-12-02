# ADR-2300: Viewport-Aware Grid Inspector for eCRF designer

- **ID:** ADR-2300
- **Date:** 2026-07-31
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Blueprint, Workspace
- **GxP-Impact:** USDM/DDF
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 3

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

## Status

Amended.

## Context

During Electronic Case Report Form (eCRF) design, study designers frequently lay out multi-column grids (e.g., 12-column layouts) without realizing how they will adapt to smaller screens (tablet and mobile). Historically, this lack of responsive preview has led to unexpected layout flattening, awkward tab-order sequences, and clipped labels during clinical trials on mobile devices. Fixing these layout issues post-deployment required running costly and time-consuming database revision cycles.

To shift these quality checks left, we required a real-time responsive simulation tool integrated into the clinical form builder.

## Decision

We implemented a client-side **Viewport-Aware Grid Inspector**:

1. **Client-Side-Only Layout Engine:** All layout simulation and warning rules are computed in the frontend via Pinia (`designer.js`). This avoids expensive network roundtrips to the backend during rapid window scaling and ensures a fluid 60fps UX.
2. **Warn, Don't Auto-Correct:** To preserve GxP compliance and schema predictability, the inspector only _flags_ layout violations (when simulated column width is under 150px). It never alters the user's layout settings or clinical schema attributes automatically.
3. **Compiler Gating with Explicit Override:** To enforce responsive validation without blocking edge-case designs, the eCRF compiler blocks transition if active warnings exist unless the designer actively acknowledges and dismisses the warning via an override checkbox (`#dismiss-warnings-checkbox`).

## Alternatives Considered

- **Backend-based responsive checks:** We evaluated compiling drafts on the backend to test layout constraints, but it was too slow for rapid client-side viewport toggling and real-time canvas resizing.
- **Auto-resizing columns:** Automatically adjusting columns to prevent overlaps was rejected because automated schema updates interfere with clinical compliance audits and GxP requirements.

## Trade-offs

- **Positive:** Reduces post-deployment eCRF schema revisions. Empowers designers to diagnose and resolve column-wrap issues in under a minute directly within the authoring canvas.
- **Negative:** Relies on client-side estimation, which approximates but does not guarantee absolute layout layout precision across all downstream mobile devices.

This decision supports requirements under Trace-8 and Trace-11.

## Amendment (2026-12-01)

Preserve reusable Vue layout primitives for Folio and Blueprint in Workspace. Apply DESIGN.md and Phase 3 rules to component ownership, density, accessibility and localization.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
