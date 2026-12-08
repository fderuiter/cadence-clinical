# Cadence Vigil

| Field             | Value                                                                                                                                                                                                      |
| ----------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Product           | Cadence Vigil                                                                                                                                                                                              |
| Tier              | 3 (Contracts frozen; Phase 5C-2 execution parity)                                                                                                                                                          |
| Schema            | `vigil` (`VigilDbContext`)                                                                                                                                                                                 |
| Route prefix      | `/api/v1/vigil`                                                                                                                                                                                            |
| Security boundary | Forced PostgreSQL tenant RLS (`GxPTenantRlsSql`), `IGxPClinicalWriteLock`, `VigilSiteScopeFilter`, `vigil.cec.chair_adjudicate` step-up signature (`consumed_signature_tokens`), Merkle-chained audit logs |

## Mission & Tier 3 Contract Freeze

Cadence Vigil owns safety case management, Serious Adverse Event (SAE) reconciliation against immutable Folio eCRF revisions, Clinical Endpoint Committee (CEC) adjudication dossiers with masked participant identifiers and 21 CFR Part 11 chair sign-off manifests, and ICH E2B(R3) ICSR XML/XSD rendering.

## Endpoints & Workflows (`/api/v1/vigil`)

- **Safety Cases & SAE Reconciliation (`VigilSafetyCaseService`, `SaeFieldComparison`):**
  - Site-scoped safety case registration, read, and Folio SAE discrepancy reconciliation.
- **Clinical Endpoint Committee (CEC) Adjudication (`VigilEndpoints`, `CecDecision`):**
  - Site-scoped routes: `POST`/`GET /api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec-dossiers`, `POST .../chair-adjudicate`
  - Direct dossier parity routes: `GET /api/v1/vigil/cec/dossiers/{id}` and `POST /api/v1/vigil/cec/dossiers/{id}/chair-adjudicate`
  - Preserves `IGxPClinicalWriteLock`, optimistic concurrency (`ExpectedVersionIndex`), step-up signature verification (`vigil.cec.chair_adjudicate`), and SHA-256 `RecordDigest` signing via `CecDecision.Sign`.

## Persistence & Migrations

- `VigilDbContextFactory`: `IDesignTimeDbContextFactory<VigilDbContext>` verified with `HasPendingModelChanges() == false`.
- Schema `vigil` owns `safety_cases`, `sae_reconciliations`, `cec_dossiers`, `consumed_signature_tokens`, and `audit_log_entries` with forced tenant RLS.
