# GxP lifecycle charter

## Ownership

Cadence Core owns attributable mutations, historical versions, Part 11
e-signatures, audit evidence and lock enforcement. Cadence Assure owns CAPA,
ICH E6(R3) critical-to-quality views, live DB lock-readiness and inspection
evidence assembly. Blueprint owns amendment and edit-check impact. Folio owns
data capture, queries, corrections, and verification workflows.

## Controls

- Derive actor, role and tenant/site scope from verified identity and Core
  authority. Record actor, reason, effective time, recorded time and version.
- Bind the signature, authenticated signer, intent and timestamp to the exact
  record revision. Enforce signature, authority and optimistic concurrency on
  the server. Preserve earlier signed versions.
- Write audited changes through the kernel command transaction. Explicitly
  restrict deletion of audited relationships and verify the Merkle chain during
  evidence retrieval.
- Keep required passed, failed, skipped and unexecuted test outcomes visible.
  Apply requirement tags only to the assertion that proves the requirement and
  use generated qualification artifacts.

## Executive Parity Scorecard evidence

- Exercise approved and rejected sign-offs, concurrent updates, status changes,
  and a committed clinical correction through the intended UI, host and database.
- Follow an amendment from Blueprint to Folio edit-check regression and down to
  the recorded form or observation revision and its audit evidence.
- In Assure, demonstrate a live lock-readiness score and blockers tied to
  critical-to-quality review and CAPA. Prove the lock blocks writes in Core.
- Generate a one-click PDF/A and Merkle Inspection Evidence Binder from a named
  snapshot. Verify integrity, signer attribution and authorized retrieval.

See the [testing guide](../TESTING.md) for requirement tags and qualification
evidence, and [Product Taxonomy and Branding ADR](../adr/platform/2026-12-01-product-taxonomy-and-branding.md) for gates.
