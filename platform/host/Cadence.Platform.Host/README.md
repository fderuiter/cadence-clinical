# Cadence Platform Host

The `Cadence.Platform.Host` service (default HTTP port `8020`, `PLATFORM_HOST_SERVICE_URL`) is the canonical ASP.NET Core modular monolith hosting Core GxP services alongside the 8 Cadence clinical product modules:

- **Core** (`/api/v1/core/...`): module catalog, Merkle audit verification/integrity, authority checks, and enrollment synchronization.
- **Blueprint** (`/api/v1/blueprint/...`): protocol design and USDM/DDF study modeling.
- **Folio** (`/api/v1/folio/...`): coding synonyms and data capture support (complemented by `Cadence.Products.Folio.Ecrf` on the kernel host).
- **Atlas** (`/api/v1/atlas/...`): site greenlight, compliance caching, delegation, and eTMF completeness webhooks.
- **Beacon** (`/api/v1/beacon/...`): subject enrollment, encrypted demographics, staff consent management, and MassTransit outbox consumers (physically separated from public `Cadence.Beacon.Portal`).
- **Assure** (`/api/v1/assure/...`): Critical-to-Quality, CAPA, and inspection readiness.
- **Allocate** (`/api/v1/allocate/...`): randomization, IP kits, CGT custody, and medical devices (`allocate` schema).
- **Vigil** (`/api/v1/vigil/...`): safety adjudication and CEC dossiers (`vigil` schema).
- **Lens** (`/api/v1/lens/...`): lab reference ranges and toxicity grading (`lens` schema).

## Study and site access

`RequireGxPCapability(...)` authorizes a request against every study and site it names, in its route, query and body, not
against any one of them:

- **One authority covers the whole request.** A study-level grant covers its own study and that study's sites. A site-level
  grant covers its site only together with the study it was issued for. A country-level grant covers a site only when the
  study directory places it in that country. Grants for different scopes do not combine.
- **What the handler reads is what counts.** A study named where the handler never looks can narrow the request but not
  open it. A route that names no study, such as one that takes only a record's identifier, needs tenant-wide authority.
- **Record routes can check the record's own study.** `RequireGxPRecordScope(filter)` hands that decision to a filter that
  loads the record, as Blueprint's build routes do.

`GxPGuardedRouteSweepTests` sends real requests to every guarded route the host maps, so a new route is covered as soon as
it is added.
