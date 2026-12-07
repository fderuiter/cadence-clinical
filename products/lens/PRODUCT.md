# Cadence Lens

| Field             | Value                                                                                                                                                                           |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Product           | Cadence Lens                                                                                                                                                                    |
| Tier              | 3 (Contracts frozen; Phase 5C-2 execution parity)                                                                                                                               |
| Schema            | `lens` (`LensDbContext`)                                                                                                                                                        |
| Route prefix      | `/api/v1/lens`                                                                                                                                                                  |
| Security boundary | Forced PostgreSQL tenant RLS (`GxPTenantRlsSql`), `IGxPClinicalWriteLock`, `IGxPScopeGuard`, 21 CFR Part 11 signatures (`consumed_signature_tokens`), Merkle-chained audit logs |

## Mission & Tier 3 Contract Freeze

Cadence Lens owns laboratory reference ranges, UCUM unit normalization, bulk range imports (CSV/XLSX), central lab abnormality flagging, CTCAE v5.0 / Hy's Law toxicity grading and staged Investigator adverse-event review governance, imaging review evidence, and telemetry ingestion.

## Workflows & Endpoints (`/api/v1/lens`)

- **Reference Ranges & Bulk Imports (`LensReferenceRangeService`, `LensLabImportService`, `LensCommands`):**
  - `POST /api/v1/lens/reference-ranges`, `GET /api/v1/lens/reference-ranges`, `PUT /api/v1/lens/reference-ranges/{id:guid}`, `DELETE /api/v1/lens/reference-ranges/{id:guid}` (soft deactivation via `LensReviseReferenceRange`)
  - Bulk import dry-run/commit CSV/XLSX endpoints and LOINC/UCUM conversion catalog.
- **Laboratory Toxicity Governance (`ILabToxicityGovernanceService`, `LabToxicityGovernanceService`, `StagedAdverseEventReview`):**
  - `GET /api/v1/lens/labs/toxicity/review-queue` (`lens.labs.toxicity.read`)
  - `POST /api/v1/lens/labs/toxicity/review/{review_id}/action` (`CONFIRM`, `DISMISS`, `ESCALATE_SAE` gated by `lens.labs.toxicity.review` step-up signature and `IGxPClinicalWriteLock`, publishing `LensGrade3ToxicityDetected`)
  - `POST /api/v1/lens/labs/toxicity/evaluate` (CTCAE v5.0 grading, Hy's Law screening, delta-check alerts)
- **Central Labs, Imaging & Telemetry:** Lab flag registration, imaging reader consensus verification, and telemetry evidence persistence.

## Persistence & Migrations

- `20261202010000_InitialLensSchema`: core `reference_ranges`, `lab_import_jobs`, `lab_flags`, `imaging_reviews`, `telemetry_evidence`, and `audit_log_entries`.
- `20261207010000_AddStagedAdverseEventReview`: adds `staged_adverse_event_reviews` with forced tenant RLS and `consumed_signature_tokens`.
- Verified against `LensDbContextDesignTimeFactory` (`HasPendingModelChanges() == false`).
