# OpenAPI specifications

The top-level `*_openapi.json` files are the OpenAPI documents the .NET services and product modules actually serve, one per service or product module (`platform` for Core + host probes, plus isolated per-product specs for `allocate`, `assure`, `atlas`, `beacon`, `blueprint`, `folio`, `lens`, and `vigil`). Don't edit them by hand.

- Regenerate them with `pnpm cadence sync-openapi-spec`. It runs `Cadence.OpenApiExporter`, which boots each host in memory and reads its OpenAPI document(s). Pass `--emit-unified <path>` when you need an on-demand unified OpenAPI bundle for release/CI packaging; at runtime in Development, the API gateway dynamically aggregates all per-contract specs at `/openapi/cadence.json`.
- Regenerate the matching `docs/api/*.md` pages with `pnpm cadence generate-api-docs`.
- The `openapi` quality gate (`pnpm cadence check openapi`) fails when either is out of date.
- For the external CDISC Library REST API OpenAPI reference specification (not served by Cadence), see [`docs/CDISC/cdisc-library-api.json`](../CDISC/cdisc-library-api.json) and [`docs/CDISC/README.md`](../CDISC/README.md).

## Remaining Python-era Web Client Types

All legacy Python OpenAPI snapshots formerly kept under `docs/openapi/` have been retired ([ADR-2816](../adr/2026-11-19-retire-orphaned-legacy-web-type-schemas.md), [ADR-2678](../adr/2026-11-24-retire-legacy-openapi-snapshot-and-isolate-legacy-web-client.md)). The per-service and per-module `.NET` contract index is generated in [`docs/api/index.md`](../api/index.md).

- Migrated web clients bind to `apps/web/src/api/generated/<contract>.ts` via `createOpenApiClient<Paths>()` in `apps/web/src/api/client.ts`.
- Remaining unmigrated Python-era calls import `openApiClient` from `apps/web/src/api/legacyClient.ts` and compile against `apps/web/src/api/types.ts` (pruned in place to **63 paths**, **69 called operations**, and **156 reachable schemas**, enforced by `apps/web/tests/api/interop_esource_and_legacy_types.spec.ts`).

[`docs/web/API_MIGRATION.md`](../web/API_MIGRATION.md) tracks moving the remaining web clients onto the `.NET` specs above; once the last legacy calls migrate, `apps/web/src/api/legacyClient.ts` and `apps/web/src/api/types.ts` can be deleted.
