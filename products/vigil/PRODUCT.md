# Cadence Vigil

Tier 3. The contract freeze permits backend extraction only. Vigil has no new UI.

Vigil owns safety cases, serious adverse event reconciliation, ICH E2B(R3) export,
and blinded Clinical Endpoint Adjudication Committee (CEC) decisions.
The staff API is grouped under `/api/v1/vigil` within the platform host and
persists operational evidence in the dedicated PostgreSQL schema `vigil`.

- Safety cases are scoped to tenant, study and site.
- SAE reconciliation uses the public Folio projection for the signed `SAE`
  form and records its revision, audit hash, comparison version, and discrepant
  field identifiers for `AE_TERM`, `AE_ONSET_DATE`, and `AE_SERIOUS`.
- E2B(R3) export reuses the existing Safety template and ICH schemas.
- CEC readers see masked dossiers and chair determinations. Finalization checks
  the linked case against the Core clinical lock and binds the step-up verified
  signer, signing intent, timestamp and exact dossier revision.
- The schema forces tenant RLS on domain tables and the Merkle audit trail.
- Vigil has zero access to Allocate persistence and no treatment-arm fields.

`Cadence.Products.Vigil.Contracts` is the only cross-product reference surface.
