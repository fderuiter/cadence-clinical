# ADR-FRONTEND-20261130-share-transport-primitives-and-typed-api-slices: Share Transport Primitives and Adopt Typed API Slices

- **ID:** ADR-FRONTEND-20261130-share-transport-primitives-and-typed-api-slices
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** apps/web/tests/api/noRawGatewayFetchRule.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SEC-001

---

## 1. Context & Problem Statement

HTTP transport plumbing across `apps/web` and `apps/subject-portal` previously drifted across multiple client stacks:

1. **Duplicated Audit Header Encoding & `ProblemDetails` Parsing (`PRD-SYS-001`):** `apps/web/src/api/changeReason.ts`, `ecrfFormsApi.ts`, `ecrfQueriesApi.ts`, `ctmsApi.ts`, and `kernel/shared.ts` duplicated RFC 8187 `X-Change-Reason` header builders, `Idempotency-Key` / `X-Sig-Token` header assembly, and RFC 9457 `ProblemDetails` field/code extraction, while `apps/subject-portal/src/api/client.js` forwarded unencoded `options.change_reason` headers that crashed browser `fetch` ByteString validation on non-ASCII characters (em dashes, `°C`, accented Latin, CJK).
2. **Fragmented Stream & Multipart Transport (`PRD-SEC-001`):** Binary stream and `FormData` upload helpers across `kernel/shared.ts`, `ctmsApi.ts`, `ingestionClient.ts`, `kernel/protocolImport.ts`, and `etmf.ts` bypassed `apps/web/src/api/client.ts` or skipped `403 K.Subscription.Expired` synchronization (`notifySubscriptionExpiredIfNeeded`).
3. **Legacy Untyped Wrapper, Raw `fetch` Calls, Unbound OpenAPI Contracts, & Oversized Modules:** Six importers called the legacy untyped `apiClient` fetch wrapper (whose module-global `pendingRequests` map aborted concurrent writes to the same `method:path`), ten web views/consoles/composables invoked raw `fetch(...)` directly, generated `.NET` OpenAPI contracts (`payments.ts`, `safety.ts`, `imaging.ts`) had zero importers, and `kernelGovernanceApi.ts` and `etmf.ts` exceeded the 500 non-empty-line slice ceiling.

## 2. Decision Drivers & Constraints

- **Single-Once RFC 8187 Audit Header Encoding (`ADR-2495`, `PRD-SYS-001`):** Every outgoing `X-Change-Reason` header in `apps/web` and `apps/subject-portal` must be encoded once as RFC 8187 `UTF-8''...` when non-ASCII or control characters are present without double-encoding pre-encoded values.
- **Zero Dependency Bloat in `apps/subject-portal` (`ADR-2551`):** Shared primitives in `packages/ui` must remain framework-neutral JavaScript with zero `openapi-fetch` dependency added to `apps/subject-portal/package.json`.
- **Cold-Boot & Modular Slice Guardrails:** Route-scoped API slices must stay out of the `<= 250 kB` cold-boot closure (`cold_boot_bundle.spec.ts`), handwritten `apps/web/src/api/**/*.ts` modules (excluding `generated/`, `types.ts`, and `knowledge.ts`) must remain `< 500` non-empty lines (`modular_merge_isolation.spec.ts`), and `legacyClient.ts`, `types.ts`, and `interop.ts` must remain untouched (`ADR-2678`).

## 3. Options Considered

### Option 1: Share Framework-Neutral Transport Primitives in `packages/ui`, Unify Web JSON/Multipart/Stream Helpers in `client.ts`, Adopt Typed Slices, and Enforce an ESLint Raw-Fetch Gate (Selected)

- **Overview:** Extract `CHANGE_REASON_HEADER`, `IDEMPOTENCY_KEY_HEADER`, `SIG_TOKEN_HEADER`, `encodeChangeReason`, `ensureEncodedChangeReasonHeader`, `buildAuditHeaders`, `buildMutationHeaders`, `buildSignedMutationHeaders`, `extractProblemErrorCode`, `extractProblemFieldErrors`, `extractProblemDetail`, and `parseContentDispositionFilename` into `packages/ui/transport.js` (re-exported from `packages/ui/index.js` and typed in `packages/ui/index.d.ts`). Consume them in `apps/subject-portal/src/api/client.js` (`dispatchApi`), `apps/web/src/api/authorization.js` (`installAuthorizedFetch`), `apps/web/src/api/client.ts`, `kernel/shared.ts`, `ecrfFormsApi.ts`, `ecrfQueriesApi.ts`, and `ctmsApi.ts`. Add `requestGatewayResponse`, `requestGatewayJson`, and `requestGatewayStream` in `apps/web/src/api/client.ts` with dynamic base URL resolution, Bearer + demo identity headers, single-flight `401` retry, and `notifySubscriptionExpiredIfNeeded` sync, routing all stream and multipart callers through `client.ts`. Bind `.NET` contracts in `paymentsApi.ts`, `safetyApi.ts`, `imagingApi.ts`, `execution/{labs,cgt,cec}.ts`, `codingApi.ts`, and `qualityApi.ts`, migrate remaining callers onto `rulesApi.ts`, `ctmsFinancialsApi.ts`, `statisticalComputing.ts`, `ingestionClient.ts`, and `auditor.ts`, delete the legacy `apiClient` module, split `kernelGovernanceApi.ts` (`kernel/governanceArtifacts.ts`) and `etmf.ts` (`etmf/normalizers.ts`, `etmf/exportsAndIntelligence.ts`) below 500 non-empty lines, and enforce `custom-vue/no-raw-gateway-fetch` in `eslint.config.mjs`.
- **Pros:**
  - Eliminates non-ASCII `X-Change-Reason` browser `TypeError` failures across both SPAs while preventing double-encoding across layered wrappers.
  - Preserves concurrent mutations by retiring the `pendingRequests` abort wrapper and ensures binary stream `403 K.Subscription.Expired` responses synchronize trial-expiry state identically to JSON requests.
  - Binds `.NET` OpenAPI contracts at compile time, keeps handwritten API slices under 500 non-empty lines, and blocks raw `fetch` regressions at lint time.
- **Cons:**
  - Scaffold endpoints not yet mounted by `.NET` minimal APIs remain typed at the slice boundary via `requestGatewayJson` / `requestGatewayStream` until backend OpenAPI schemas are exported.

### Option 2: Add `openapi-fetch` to `apps/subject-portal` and Keep Separate Stream Wrappers in `apps/web`

- **Overview:** Install `openapi-fetch` in `apps/subject-portal` and patch individual `X-Change-Reason` callers and stream helpers in place across `apps/web/src/api/`.
- **Pros:**
  - Fewer slice extractions in `apps/web/src/api/`.
- **Cons:**
  - Expands `apps/subject-portal` runtime dependencies, retains duplicate `ProblemDetails` and stream error plumbing across five web modules, and leaves raw `fetch` regressions unguarded.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Sharing zero-dependency transport and Part 11 header/error primitives in `packages/ui` while consolidating web stream/multipart/JSON dispatch in `apps/web/src/api/client.ts` and adopting modular `< 500`-line API slices satisfies `PRD-SYS-001` and `PRD-SEC-001` without growing `apps/subject-portal` dependencies or cold-boot bundle size.

## 5. Consequences & Trade-offs

- **Positive Impact:** Outgoing `X-Change-Reason` headers encode once with RFC 8187 in both apps; eTMF and kernel stream downloads propagate `SUBSCRIPTION_EXPIRED_GUIDANCE` and `notifySubscriptionExpiredIfNeeded` on `403 K.Subscription.Expired`; `payments.ts`, `safety.ts`, and `imaging.ts` OpenAPI schemas are actively typechecked; all handwritten `apps/web/src/api/*.ts` modules stay below 500 non-empty lines; and zero raw gateway `fetch` calls remain in web views, components, composables, or stores.
- **Negative Impact / Technical Debt:** Unmounted scaffold routes in `paymentsApi.ts`, `safetyApi.ts`, `qualityApi.ts`, `rulesApi.ts`, and `ctmsFinancialsApi.ts` continue using `requestGatewayJson` until their `.NET` endpoints publish OpenAPI operations.
- **Mitigation Strategy:** `pnpm cadence check api-clients`, `modular_merge_isolation.spec.ts`, `cold_boot_bundle.spec.ts`, and `custom-vue/no-raw-gateway-fetch` continuously enforce contract compilation, slice size ceilings, cold-boot budgets, and API-layer encapsulation.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/subject-portal`, `apps/web`, `scripts/eslint/`, `eslint.config.mjs`, `docs/adr/frontend/`, `docs/DOCUMENTATION_INDEX.md`.
- **Verification Plan:** Verified via `pnpm --filter ui build`, `pnpm --filter ui test`, `pnpm --filter subject-portal test`, `pnpm --filter web test`, `pnpm -r typecheck`, `pnpm lint`, `pnpm build`, and `pnpm cadence check --pre-commit`.
