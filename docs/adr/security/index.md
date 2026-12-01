# API Gateway, Security & Identity ADRs (`security`)

Active Architectural Decision Records for **2. API Gateway, Security & Identity**.

- [ADR Hub](../index.md) · [ADR Template](../TEMPLATE.md) · [Frozen Legacy Decisions](../legacy-index.md#2-api-gateway-security--identity)
- Scaffold a new decision in this shard with `pnpm cadence scaffold adr --domain security "<title>"`.
- Entries below use `# ADR-SECURITY-YYYYMMDD-<slug>: <title>` and are sorted alphabetically by filename.

## Decisions

- [ADR-SECURITY-20261128-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens: Bind Scope Claims and Image Verification in Biometric Liveness Tokens](2026-11-28-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens.md) (2026-11-28)
- [ADR-SECURITY-20261128-proxy-aware-openapi-transformers-and-edge-https-redirects: Proxy-Aware OpenAPI Transformers and Edge HTTPS Redirects](2026-11-28-proxy-aware-openapi-transformers-and-edge-https-redirects.md) (2026-11-28)
- [ADR-SECURITY-20261128-validate-service-gateway-storage-database-and-cors-options-on-startup: Validate Service, Gateway, Storage, Database, and CORS Options on Startup](2026-11-28-validate-service-gateway-storage-database-and-cors-options-on-startup.md) (2026-11-28)
- [ADR-SECURITY-20261128-validate-signing-options-at-host-startup: Validate signing options at host startup](2026-11-28-validate-signing-options-at-host-startup.md) (2026-11-28)
- [ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope: Bind SMART signing keys to tenant and EHR endpoints to study and site scope](2026-11-30-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope.md) (2026-11-30)
- [ADR-SECURITY-20261130-retire-gateway-tenant-readonly-shim: Retire Gateway IsTenantReadOnlyAsync Entitlement Cache Shim](2026-11-30-retire-gateway-tenant-readonly-shim.md) (2026-11-30)
- [ADR-SECURITY-20261201-exempt-read-only-post-endpoints-and-govern-mcp-agent-grants-and-kill-switches: Exempt Read-Only POST Endpoints and Govern MCP Agent Grants and Kill Switches](2026-12-01-exempt-read-only-post-endpoints-and-govern-mcp-agent-grants-and-kill-switches.md) (2026-12-01)
