# Workspace information architecture charter

## Ownership

Cadence Workspace is the unified staff SPA, deployed as
`Cadence.Workspace.Web` on Vue and Vite. It owns the staff shell, study context,
Cmd+K universal search, shared clinical tables, Subject/Site/Protocol slide-over
drawers and the governed AI proposal experience. The active product supplies its
semantic accent over crisp neutral surfaces.
See the [active Workspace decisions](../adr/README.md#product-scope-lookup).

## Navigation and data

- Use the approved staff destinations for Blueprint, Folio, Atlas, Beacon and
  Assure. Reserve Allocate, Vigil and Lens contracts and defer new Tier 3 UI
  until Tier 1 external pilot readiness.
- Keep the current study, workflow and row context when opening a drawer.
  Return focus to the initiating control when the drawer closes.
- Scope search and every detail response on the server by tenant, study, site
  and authority. Conceal Allocate treatment arms at the database and
  contract boundaries.
- Render human-readable labels, clinical units and explicit workflow status.
  Use tabular numerals in grids and follow [DESIGN.md](../../DESIGN.md) for
  tokens, contrast, states and restraint.
- Show governed AI proposals with verifiable sources, exact revision and
  signature eligibility from the server. Apply changes after human sign-off.

## Executive Parity Scorecard evidence

- Prove keyboard navigation and scope-aware search across Blueprint, Folio
  and Atlas with a real staff account and database.
- Complete a Folio reference-visit data-entry, correction, querying and
  verification journey while retaining clinical context and audit evidence.
- Exercise an Atlas grant registration through the actual authorization path.
  Confirm staff actions reflect effective delegation in less than one second.
- Provide actionable, signed proposal review and verify the cited source for
  the exact evidence revision.
