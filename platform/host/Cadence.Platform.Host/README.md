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
