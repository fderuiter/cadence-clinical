# API Gateway, Security & Identity ADRs (`security`)

Architectural Decision Record inventory for **2. API Gateway, Security & Identity**. Use the [decision register](../README.md) for active decisions by product scope.

- [ADR Hub](../index.md) · [ADR Template](../TEMPLATE.md) · [Frozen Legacy Decisions](../legacy-index.md#2-api-gateway-security--identity)
- Scaffold a new decision in this shard with `pnpm cadence scaffold adr --domain security "<title>"`.
- Entries below use `# ADR-SECURITY-YYYYMMDD-<slug>: <title>` and are sorted alphabetically by filename.

## Decisions

- [ADR-SECURITY-20261128-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens: Bind Scope Claims and Image Verification in Biometric Liveness Tokens](2026-11-28-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens.md) (2026-11-28)
- [ADR-SECURITY-20261128-proxy-aware-openapi-transformers-and-edge-https-redirects: Proxy-Aware OpenAPI Transformers and Edge HTTPS Redirects](2026-11-28-proxy-aware-openapi-transformers-and-edge-https-redirects.md) (2026-11-28)
- [ADR-SECURITY-20261128-validate-service-gateway-storage-database-and-cors-options-on-startup: Validate Service, Gateway, Storage, Database, and CORS Options on Startup](2026-11-28-validate-service-gateway-storage-database-and-cors-options-on-startup.md) (2026-11-28)
- [ADR-SECURITY-20261128-validate-signing-options-at-host-startup: Validate signing options at host startup](2026-11-28-validate-signing-options-at-host-startup.md) (2026-11-28)
- [ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope: Bind SMART signing keys to tenant and EHR endpoints to study and site scope](2026-11-30-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope.md) (2026-11-30)
- [ADR-SECURITY-20261130-fail-closed-json-scoping-guard-and-standalone-row-caps: Fail-Closed JSON Scoping Guard and Standalone Row Caps](2026-11-30-fail-closed-json-scoping-guard-and-standalone-row-caps.md) (2026-11-30)
- [ADR-SECURITY-20261130-persist-encrypted-data-protection-keys-on-volumes: Persist Encrypted Data Protection Keys on Volumes](2026-11-30-persist-encrypted-data-protection-keys-on-volumes.md) (2026-11-30)
- [ADR-SECURITY-20261130-retire-gateway-tenant-readonly-shim: Retire Gateway IsTenantReadOnlyAsync Entitlement Cache Shim](2026-11-30-retire-gateway-tenant-readonly-shim.md) (2026-11-30)
- [ADR-SECURITY-20261209-atlas-blinding-hygiene-and-emergency-disclosure-boundary: Atlas Blinding Hygiene and Emergency Disclosure Boundary](2026-12-09-atlas-blinding-hygiene-and-emergency-disclosure-boundary.md) (2026-12-09)
- [ADR-SECURITY-20261209-deferred-sig-token-enlistment-and-keyed-hmac-receipts: Ambient Deferred Signature Token Enlistment, Keyed HMAC-SHA256 Receipts, and Regulated Route Enforcement](2026-12-09-deferred-sig-token-enlistment-and-keyed-hmac-receipts.md) (2026-12-09)
- [ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness: HMAC-Signed SMART Launch Context, Cross-Host 1-Second Authority Freshness, Privileged Session Ceilings, and Zero-Disclosure Scope Intersection](2026-12-11-smart-launch-scope-intersection-and-authority-freshness.md) (2026-12-11)
- [ADR-SECURITY-20261212-asymmetric-audit-checkpoints-and-unified-legal-hold-guard: Asymmetric Signed Audit Checkpoints and Unified Fail-Closed Kernel Legal-Hold Guard](2026-12-12-asymmetric-audit-checkpoints-and-unified-legal-hold-guard.md) (2026-12-12)
- [ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract: Patient Identity Authorization, Visibility-Filtered Search, and Audited Disclosure Contract](2026-12-13-patient-identity-authorization-and-disclosure-contract.md) (2026-12-13)
- [ADR-SECURITY-20261214-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration: Beacon In-Deployment HTTP Liveness Evaluator and Server-Derived Participant Scope Hydration](2026-12-14-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration.md) (2026-12-14)
- [ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane: Kernel-Mediated Durable Authority, Session, and Revocation Control Plane](2026-12-14-kernel-mediated-durable-authority-session-and-revocation-control-plane.md) (2026-12-14)
- [ADR-SECURITY-20261216-shard-architecture-baselines-and-retire-dead-rbac-grants: Shard Architecture Baselines and Retire Dead Static RBAC Grants](2026-12-16-shard-architecture-baselines-and-retire-dead-rbac-grants.md) (2026-12-16)
- [ADR-SECURITY-20261219-unified-spdx-license-gate-fluentassertions-apache-pin-and-cyclonedx-sboms: Unified SPDX License Gate, Apache-2.0 FluentAssertions 7.x Pin, and Attested CycloneDX Release SBOMs](2026-12-19-unified-spdx-license-gate-fluentassertions-apache-pin-and-cyclonedx-sboms.md) (2026-12-19)
- [ADR-SECURITY-20261230-durable-export-signature-sidecars-and-dual-mode-zip-verification: Durable Export Signature Sidecars and Dual-Mode ZIP Archive Verification](2026-12-30-durable-export-signature-sidecars-and-dual-mode-zip-verification.md) (2026-12-30)
- [ADR-SECURITY-20261230-workspace-identity-readiness-cross-tab-convergence-and-step-up-mfa: Workspace OIDC Readiness State Machine, Cross-Tab Gateway Convergence, and All-Role Step-Up MFA](2026-12-30-workspace-identity-readiness-cross-tab-convergence-and-step-up-mfa.md) (2026-12-30)
- [ADR-SECURITY-20270101-workspace-http-security-boundary-sri-and-contribution-admission: Workspace HTTP Security Boundary, Build-Time SRI, and Sealed Contribution Admission (WORK-ADR-703)](2027-01-01-workspace-http-security-boundary-sri-and-contribution-admission.md) (2027-01-01)
