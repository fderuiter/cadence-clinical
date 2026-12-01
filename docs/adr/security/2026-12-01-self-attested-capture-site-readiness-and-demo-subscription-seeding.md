# ADR-SECURITY-20261201-self-attested-capture-site-readiness-and-demo-subscription-seeding: Self-Attested Capture Site Readiness and Demo Subscription Seeding

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SUB-001, PRD-SYS-001, PRD-SYS-004, PRD-SYS-192

---

## 1. Context & Problem Statement

Default self-service `CommercialTier.Individual` workspaces provision only `ProductFamily.Blueprint` and `ProductFamily.Capture` (`apps/kernel-api/src/Onboarding/TrialOnboardingService.cs`), matching the standalone packaging rule in `docs/strategy/PRODUCT_CATALOG.md`. However, `ProductFamilyGuardMiddleware` (`packages/security/src/Authentication/ProductFamilyGuardMiddleware.cs`) restricted `/api/v1/execution/sites` and `/api/v1/execution/site-compliance` to `Orbit`, while `SiteComplianceApplicationService.ActivateSiteAsync` and `SubjectApplicationService.AdvanceStateAsync` require a completed `SITE_ACTIVATION` row in `SiteComplianceCache` before activating a site or enrolling a screened subject.

Three related gaps also blocked end-to-end self-service trial and `cadence-local` workflows:

1. `DevelopmentDemoData.SeedAsync` (`apps/kernel-api/src/DevelopmentDemoData.cs`) seeded no `Subscription` for `cadence-local`, causing `KernelTenantEntitlementReader` to return no `Orbit`, `Vigil`, `Lens`, or `Assure` entitlements and `/api/v1/kernel/entitlements/tier` to fail with `404 K.Commercial.SubscriptionUnknown`.
2. `TrialOnboardingService.BootstrapAsync` defined `TRIAL_DATA_MANAGER` (`lock.apply`) without granting it to the founder, leaving `LocksSection.vue` in read-only posture for solo founders.
3. Inline site creation and linking handlers in `AddParticipantForm.vue` and `SiteActivationPanel.vue` mutated local Pinia arrays without awaiting `syncCallerSiteScope`, leaving OIDC `site_id` claims stale and triggering `403 FORBIDDEN_SCOPE` on immediate Execution requests.

## 2. Decision Drivers & Constraints

- **Standalone `Blueprint` + `Capture` Packaging (`PRD-SUB-001`, `PRD-SYS-192`):** `Individual` workspaces must activate sites and enroll screened participants without purchasing `ProductFamily.Orbit`.
- **Fail-Closed `Orbit` eTMF Completeness (`ADR-2605`, `PRD-SYS-004`):** Workspaces whose gateway-signed `X-Tenant-Product-Families` posture includes `Orbit` must continue enforcing automated eTMF completeness and reject manual readiness attestation (`409 ORBIT_ETMF_REQUIRED`).
- **Auditable GxP Readiness Evidence (`PRD-SYS-001`):** Self-attested site readiness must require `site_compliance:activate`, site scope, `X-Change-Reason`, all four canonical regulatory readiness items (`IRB_IEC_APPROVAL`, `INVESTIGATOR_PROTOCOL_SIGNATURE`, `DELEGATION_QUALIFICATION_LOG`, `SITE_INITIATION_READINESS`), a bitemporal `SiteActivationPeriod`, and an immutable `SPONSOR_READINESS_ATTESTATION` audit entry preserving `_action_changes` (`verified_artifacts`).
- **Separation of Duties (`ADR-2823`):** Keep `sponsor_dm` read-only for participant mutations outside `trial-*` workspaces and preserve `K.Assertion.SelfReleaseDenied` on `ReleaseLock`.

## 3. Options Considered

### Option 1: Audited Self-Attested Site Readiness for Non-`Orbit` `Capture` Workspaces + Seeded `Complete` Demo Subscription (Selected)

- **Overview:** Allow `ProductFamily.Capture` or `ProductFamily.Orbit` on `/api/v1/execution/sites` and `/api/v1/execution/site-compliance` while keeping `/api/v1/etmf` and `/api/v1/execution/webhooks/etmf` restricted to `Orbit`. Add `POST /api/v1/execution/sites/{siteId}/attest-readiness` guarded by `site_compliance:activate`, site scope, `X-Change-Reason`, and `!principal.HasProductFamily(ProductFamily.Orbit)`. Seed an active `CommercialTier.Complete` subscription and tenant-scoped `subscription.switch_tier` grants in `DevelopmentDemoData`, grant `TRIAL_DATA_MANAGER` to trial founders, and await `syncCallerSiteScope` after inline site registration or linking.
- **Pros:**
  - Unblocks standalone `Capture` site activation and participant enrollment while keeping `Individual` restricted to `Blueprint` and `Capture`.
  - Prevents `Orbit` workspaces from bypassing automated eTMF completeness (`409 ORBIT_ETMF_REQUIRED`).
  - Records full bitemporal `SiteActivationPeriod` and `SPONSOR_READINESS_ATTESTATION` audit provenance via `GxPAuditInterceptor`.
  - Restores all live screens and `/plans` tier switching on `cadence-local`, founder study locking, and OIDC site claim synchronization.
- **Cons:**
  - Adds one Minimal API endpoint (`AttestSiteReadiness`) and a lazy-loaded checklist branch in `SiteActivationPanel.vue`.

### Option 2: Add `ProductFamily.Orbit` to `CommercialTier.Individual` or Skip `SITE_ACTIVATION` Checks

- **Overview:** Bundle `Orbit` into `Individual` trials or bypass `SiteComplianceCache` checks during subject enrollment when `Orbit` is absent.
- **Pros:**
  - Requires no readiness attestation endpoint or checklist UI.
- **Cons:**
  - Bundling `Orbit` violates standalone packaging in `docs/strategy/PRODUCT_CATALOG.md`; skipping `SITE_ACTIVATION` removes sponsor greenlight accountability and GxP audit evidence before subject enrollment.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 honors standalone `Blueprint` + `Capture` commercial packaging, enforces signed gateway `Orbit` posture fail-closed so automated eTMF gates cannot be bypassed when licensed, and records complete 21 CFR Part 11 audit provenance for external regulatory site readiness.

## 5. Consequences & Trade-offs

- **Positive Impact:** `Individual` and standalone `Capture` workspaces can attest external regulatory site readiness, activate sites, enroll participants, refresh inline site OIDC claims, and apply study locks, while `cadence-local` boots with an active `Complete` subscription and working `/plans` tier switches.
- **Negative Impact / Technical Debt:** Standalone `Capture` tracks external regulatory artifacts by attestation codes rather than storing binary eISF documents (intentionally out of scope outside `Orbit`).
- **Mitigation Strategy:** `SiteActivationPanel.vue` states clearly that binary document uploads and automated completeness checks require `Orbit` eTMF, and `SiteComplianceEndpoints` rejects manual attestation with `409 Conflict` whenever `Orbit` is entitled.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `packages/database`, `packages/demo-fixtures`, `apps/execution`, `apps/kernel-api`, `apps/web`, `docs/openapi`, `docs/api`, `docs/adr/security/`.
- **Verification Plan:** Verified via `CadenceSecurityUnitTests`, `SiteComplianceApplicationServiceTests`, `SiteComplianceEndpointsRoutingTests`, `CommercialAndOnboardingUnitTests`, `Cadence.Architecture.Tests`, Vitest (`capture_self_attested_site_readiness.spec.ts`, `StudyCanvasView.spec.js`, `executionApi.test.js`), OpenAPI/API client sync gates, and `cadence check`.
