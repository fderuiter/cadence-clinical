# Cadence Lens

Lens owns lab reference-range interpretation, DICOM imaging review workflows, and device telemetry provenance. It is a Tier 3 product under contract freeze. Phase 5B includes no new UI.

| Contract              | Value                             |
| --------------------- | --------------------------------- |
| PostgreSQL schema     | `lens`                            |
| Staff API             | `/api/v1/lens`                    |
| Cross-product surface | `Cadence.Products.Lens.Contracts` |

## Workflows

- **Central labs** derive an interpretation from an observation revision and an applicable reference interval. Core owns the observation.
- **Reference ranges** capture test code, units, LOINC mapping, age and sex applicability, and optional site-specific bounds. CSV/XLSX imports retain preview, committed job receipts, and study/site-scoped batch history. Imported bounds retain their source units.
- **Imaging** composes immutable, de-identified DICOM provenance with independent blinded reader assessments. The imaging service owns ingestion and certificate verification.
- **Telemetry** links an existing observation revision to originating device and channel metadata.

Staff requests are bound to the caller's tenant, study, and site. The `lens` schema enforces forced tenant row-level security for its domain and audit tables. Lens never queries or grants access to the `allocate` schema.
