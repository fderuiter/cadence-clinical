# Cadence Allocate

| Field             | Value                                                                                                                                                                                           |
| ----------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Product           | Cadence Allocate                                                                                                                                                                                |
| Tier              | 3 (Contracts frozen; Phase 5C-2 execution parity)                                                                                                                                               |
| Schema            | `allocate` (`AllocateDbContext`)                                                                                                                                                                |
| Route prefix      | `/api/v1/allocate`                                                                                                                                                                              |
| Security boundary | Dedicated PostgreSQL role (`cadence_allocate_role`), forced tenant RLS, blinding isolation RLS (`cadence.blinding_scope = 'allocate'`), 21 CFR Part 11 signatures, `23000` append-only triggers |

## Mission & Tier 3 Contract Freeze

Cadence Allocate owns clinical randomization lists, permuted-block and Pocock-Simon minimization assignment, AES-256-GCM encrypted arm assignments, blinded-safe receipts, emergency unblinding governance, RTSM IP kit custody/reconciliation, Cell and Gene Therapy (CGT) vein-to-vein chain of custody, and investigational medical device UDI/deficiency/quarantine workflows.

Per ADR `2026-12-01-product-taxonomy-and-branding`, Tier 3 contracts are frozen (0% active roadmap allocation). Core owns canonical study, site, and participant identities (`K-SCOPE-1`, `K-XS-1`).

## Migrated Services & Endpoints (`/api/v1/allocate`)

- **Randomization Governance (`IAllocateSchemeGovernanceService`, `AllocateSchemeGovernanceService`):**
  - `POST /api/v1/allocate/randomization/schemes` (draft versioned permuted-block or minimization scheme; `allocate.randomization.write`)
  - `POST /api/v1/allocate/randomization/schemes/{schemeId:guid}/approve` (separation-of-duties approval + step-up signature `allocate.randomization.approve`)
  - `GET /api/v1/allocate/randomization/schemes` (blinded-safe summary without arm lists)
  - `POST /api/v1/allocate/subjects/{subjectId}/randomize` (blinded participant allocation + optional kit assignment + step-up signature `allocate.randomization.subject`)
  - Preserves legacy `/schemes`, `/randomizations`, `/allocations`, `/unblinding/emergency`, and `/supply` routes.
- **RTSM IP Kit Inventory & Reconciliation (`IAllocateIpKitService`, `AllocateIpKitService`):**
  - `POST /api/v1/allocate/rtsm/kits/validate-scan`, `POST /api/v1/allocate/rtsm/kits/reconcile-batch` (`allocate.rtsm.reconcile_batch` signature), `POST /api/v1/allocate/rtsm/kits/seed-inventory`
  - `GET /api/v1/allocate/rtsm/kits/certificates/{certificateId}`, `GET /api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}`
- **CGT Vein-to-Vein Chain of Custody (`IAllocateCgtService`, `AllocateCgtService`):**
  - `POST /api/v1/allocate/rtsm/cgt/{apheresis,milestone,manufacturing-bind,bedside-verify,infuse,returns,destruction-certificate,verify-barcode}` (ISBT-128 DIN validation, cryogenic excursion quarantine, dual-verifier/dual-witness v3 HS256 step-up tokens, HMAC barcode verification)
  - `GET /api/v1/allocate/rtsm/cgt/{chain-of-custody/{studyId}/{subjectId},certificates/{studyId},reconciliations/{studyId}}`
- **Investigational Medical Devices (`IAllocateDeviceService`, `AllocateDeviceService`, `UdiParser`):**
  - `POST /api/v1/allocate/devices/{parse-udi,inventory,dispense,deficiencies,quarantine,quarantine/release}` (GS1/HIBCC UDI decoding, dispensation quarantine/expiry gate, SADE auto-quarantine, step-up quarantine release)
  - `GET /api/v1/allocate/devices/{inventory,deficiencies,deficiencies/{deficiency_id},quarantine,investigation-summary}`

## PostgreSQL Isolation & Migrations

- `20261201010000_InitialAllocateSchema`: base blinding role, `allocate_*` tables, and `23000` immutability triggers.
- `20261207010000_AddAllocateRtsmCgtDevicesAndGovernance`: reconciles `audit_log_entries`, creates `consumed_signature_tokens`, adds 14 governed Allocate tables with forced tenant RLS (`GxPTenantRlsSql`), restrictive blinding RLS on `randomization_list_slots` and `randomization_allocations`, and `23000` append-only triggers (`AllocateRtsmTriggerSql`).
- Verified against `AllocateDbContextDesignTimeFactory` (`HasPendingModelChanges() == false`).
