# Clinical Kernel charter

[Product Taxonomy and Branding ADR](../adr/platform/2026-12-01-product-taxonomy-and-branding.md) sets delivery priorities.
See the [active Core decisions](../adr/README.md#product-scope-lookup).
The [Clinical Kernel specification](../kernel/CLINICAL_KERNEL_SPECIFICATION.md)
defines clinical semantics and invariants.

## Ownership

Cadence Core owns the canonical USDM protocol graph and version lineage, study,
site and participant registries, clinical observations, bi-temporal history,
scope and authority, attestations, locks, and Merkle-chained audit evidence.
Product slices own workflow and use typed kernel identifiers, module SDK commands,
public contracts and durable events.

## Constraints

- Apply K-SCOPE-1 and K-TRUTH-1 to new concepts. Evidence exchange formats and
  documents derive from the kernel record and carry provenance.
- Apply K-XS-1 and K-XS-2 at project boundaries. Resolve actor and scope from
  verified claims plus current authority. Revalidate authority at mutation time.
- Enforce tenant/site RLS under the actual runtime PostgreSQL roles. Each product
  reads its own schema and assembles cross-product views through authorized contracts.
- Keep treatment arms in `allocate` behind a dedicated role and RLS. Prove denial
  under the Folio, Atlas, Workspace and participant-edge roles with real PostgreSQL.
- Use a single governed, retry-safe command path for clinical state mutations.
  Capture audit, version, actor and reason atomically.

## Executive Parity Scorecard evidence

- Blueprint compiles versioned USDM into a reproducible build. A targeted
  amendment shows affected requirements and edit checks, preserves prior evidence,
  and replaying the same inputs yields the same output.
- Atlas greenlight, an effective delegation and Beacon enrollment govern the
  same Core site and participant. Measure delegation-to-effective RBAC below one
  second from committed change to observable authorization.
- Folio amendments or corrections preserve governing revision and audit lineage.
  Assure derives lock-readiness from scoped evidence and Core enforces the lock.
- Tests carry the corresponding `[KernelRule("K-…")]` attributes. Run the
  real-role integration checks with the declared database and tested revision.
