# platform API

Generated from `docs/openapi/platform_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/core/audit/integrity` | GetCoreAuditIntegrity | Verifies cryptographic integrity of the caller's durable PostgreSQL audit ledger and Kernel seals. |
| `GET` | `/api/v1/core/audit/verify` | VerifyCoreAuditChain | Verifies cryptographic integrity of the caller's durable PostgreSQL Merkle audit chain. |
| `GET` | `/api/v1/core/authority/check` | CheckCoreAuthority | Evaluates whether the caller holds the specified GxP capability. |
| `POST` | `/api/v1/core/authority/evaluate` | EvaluateCoreAuthorityBatch | Evaluates a bounded batch of GxP capabilities for the authenticated caller within an optional study, site, or scope key. |
| `POST` | `/api/v1/core/enrollments/{enrollmentId}/status` | CoreChangeEnrollmentStatus | Transitions a Core enrollment lifecycle status with gap-free enrollment numbering on Enrolled. |
| `GET` | `/api/v1/core/modules` | ListPlatformModules | Lists active Cadence product modules registered in the platform host. |
| `GET` | `/api/v1/core/operations/incidents` | ListCoreOperationalIncidents | Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. |
| `GET` | `/api/v1/core/operations/readiness` | GetCoreOperationalReadiness | Returns authorized per-operation-family readiness and active deployment identity. |
| `POST` | `/api/v1/core/operations/requalify` | RequalifyCoreOperationFamily | Triggers fresh readiness requalification for a degraded operation family. |
| `GET` | `/api/v1/core/signatures/receipts` | ListCoreSignatureReceipts | Lists tenant-scoped 21 CFR Part 11 electronic signature receipts with bounded filtering. |
| `GET` | `/api/v1/core/signatures/receipts/{signatureId}/verify` | VerifyCoreSignatureReceipt | Verifies keyed HMAC-SHA256 integrity of a persisted 21 CFR Part 11 signature receipt. |
| `GET` | `/api/v1/core/telemetry/signals` | GetCoreTelemetrySignals | Returns authorized, tenant-scoped, post-sanitization operational telemetry correlation signals. |
| `GET` | `/api/v1/platform/status` | PlatformStatus | Returns the Cadence Platform Host operational status. |
| `GET` | `/healthz` | PlatformHealthCheck | Cadence Platform modular monolith health probe. |
