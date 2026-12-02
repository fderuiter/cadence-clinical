# Beacon participant portal charter

## Ownership

Cadence Beacon owns participant consent, comprehension, eCOA/ePRO,
participant-facing enrollment workflow, and amendment re-consent. Cadence Core
owns canonical enrollment, consent status, signature, provenance and historical
revisions. The public Vue/Vite edge deploys as `Cadence.Beacon.Portal`.
See the [active Beacon decisions](../adr/README.md#product-scope-lookup).

## Perimeter and interaction

- Deploy the participant host physically apart from staff and platform hosts.
  Use dedicated identities, restricted ingress and a narrow participant API.
  Enforce participant scope on each request and queued submission.
- Display localized consent content pinned to the approved version. Record
  comprehension gates, biometric liveness evidence and signing intent through
  the controlled consent workflow. Verify that amendment re-consent blocks
  study actions when required by the governing version.
- Keep eCOA usable on mobile and tablet during connectivity loss. Distinguish
  pending local work, confirmed sync and actionable failure. Replay with stable
  idempotency keys and reconcile conflicts against authoritative server state.
- Follow [DESIGN.md](../../DESIGN.md) for calm density, readable copy,
  accessible controls, and meaningful success and error states.

## Executive Parity Scorecard evidence

- Demonstrate multilingual consent, comprehension failure and recovery,
  liveness, signed consent, a versioned amendment and successful re-consent.
- Demonstrate offline eCOA, restart and reconnect with a mobile or tablet
  profile. Confirm duplicate replay creates one attributable result.
- Exercise a lost eligibility or withdrawn consent case and prove the
  participant edge denies further submissions while preserving prior evidence.
- Prove participant identities cannot reach staff routes or read out-of-scope
  records and treatment allocations.
