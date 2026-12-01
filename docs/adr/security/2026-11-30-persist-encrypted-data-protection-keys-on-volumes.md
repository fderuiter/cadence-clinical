# ADR-SECURITY-20261130-persist-encrypted-data-protection-keys-on-volumes: Persist Encrypted Data Protection Keys on Volumes

- **ID:** ADR-SECURITY-20261130-persist-encrypted-data-protection-keys-on-volumes
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** security
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.UnitTests/Security/DataProtectionPersistenceTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

ASP.NET Core registers the Data Protection subsystem automatically through `WebApplication.CreateBuilder()`. Previously, neither `AddCadenceWebDefaults()` (`packages/telemetry/src/CadenceTelemetryExtensions.cs`) nor `AddCadenceSecurity()` (`packages/security/src/DependencyInjection/CadenceSecurityServiceCollectionExtensions.cs`) configured `SetApplicationName`, `PersistKeysToFileSystem`, or key encryption at rest across Cadence's 18 .NET hosts. Inside non-root `USER app` containers built from `docker/Dockerfile.dotnet`, ASP.NET Core could neither persist nor encrypt key rings across restarts, falling back to unencrypted process-ephemeral keys that invalidated `IDataProtector`-protected state on every container restart or rolling deployment and prevented horizontal replica scaling.

## 2. Decision Drivers & Constraints

- **Stateless Host Independence (`ServiceTopology`):** The `gateway` (`apps/gateway/src/Program.cs`) and `designer` (`apps/designer/src/Program.cs`) hosts have `Database: false` (`packages/topology/src/ServiceTopology.cs`) and must remain completely free of PostgreSQL connections and EF Core migrations.
- **Authenticated Encryption at Rest (`ADR-2494`):** XML key rings persisted to container volumes must encrypt secret `<masterKey>` material at rest using AES-256-GCM (96-bit random nonce, 128-bit authentication tag, key-id additional authenticated data) rather than storing plaintext XML secrets.
- **Fail-Closed Startup Without Secret Leakage (`ADR-2260`, `PRD-SYS-001`):** Every host running with key persistence enabled must validate `CADENCE_DATA_PROTECTION_KEY` (Base64-encoded 32-byte key) during `IStartupValidator.Validate()` / `StartAsync()`, failing closed with an error naming `CADENCE_DATA_PROTECTION_KEY` and never echoing secret values.
- **Non-Root Container Hardening & Offline Test Isolation:** `docker/Dockerfile.dotnet` must retain `USER app` as its final runtime user while provisioning a writable `0700` key directory owned by `app:app`, and offline `TestServer` / `StartupValidationFactory` test hosts must run with in-memory ephemeral rings (`InMemoryXmlRepository`) and write nothing to host disk.

## 3. Options Considered

### Option 1: Per-Service Filesystem Key Rings Encrypted with AES-256-GCM on Mounted Volumes (Selected)

- **Overview:** Isolate every service's Data Protection key ring via `SetApplicationName(builder.Environment.ApplicationName)` in `AddCadenceWebDefaults()`, `AddCadenceSecurity()`, and `AddCadenceDataProtection()`. Persist XML key rings to `<CADENCE_DATA_PROTECTION_KEYS_PATH>/<ApplicationName>` via `FileSystemXmlRepository` and encrypt `<masterKey>` elements at rest using `AesGcmXmlEncryptor` / `AesGcmXmlDecryptor` keyed by the 32-byte Base64 `CADENCE_DATA_PROTECTION_KEY`, validated on host startup with `ValidateOnStart()`. Wire `builder.AddCadenceDataProtection()` directly in `apps/gateway/src/Program.cs` (enforced by `ArchitectureSentinelTests`) and automatically inside `AddCadenceSecurity()` for the remaining 17 services. Provision `/var/lib/cadence/dpkeys` owned by `app:app` (`0700`) before `USER app` in `docker/Dockerfile.dotnet`, mount the `dataprotection_keys` volume across all 18 .NET services in `docker/docker-compose.yml`, supply `data-protection-key` (`CADENCE_DATA_PROTECTION_KEY`) and `CADENCE_DATA_PROTECTION_KEYS_PATH` in `apps/apphost/src/Program.cs`, and default offline `TestServer` / `StartupValidationFactory` hosts to `InMemoryXmlRepository`.
- **Pros:**
  - ✅ Covers all 18 .NET hosts uniformly while keeping `gateway` and `designer` completely independent of PostgreSQL.
  - ✅ Encrypts `<masterKey>` XML elements at rest with authenticated AES-256-GCM (`v1:<base64(nonce||ciphertext||tag)>` bound to key-id AAD) without external KMS or Redis dependencies.
  - ✅ Isolates cross-service `IDataProtector` payloads cryptographically via `SetApplicationName` while allowing replicas of the same service to share a mounted volume subdirectory.
  - ✅ Keeps offline unit and startup-validation test suites hermetic and zero-disk via `InMemoryXmlRepository`.
- **Cons:**
  - ❌ Requires operators and local standalone `dotnet run` sessions to supply `CADENCE_DATA_PROTECTION_KEY` alongside `GATEWAY_SECRET`.

### Option 2: Persist Data Protection Keys in PostgreSQL (`PersistKeysToDbContext`)

- **Overview:** Store Data Protection XML keys in a shared PostgreSQL table via `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`.
- **Pros:**
  - ✅ Centralizes key storage in the existing operational database for database-backed services.
- **Cons:**
  - ❌ Violates `ServiceTopology` boundaries by forcing stateless `gateway` and `designer` hosts to depend on PostgreSQL availability and schema migrations.

### Option 3: Retain Unencrypted Ephemeral Keys in Container Memory

- **Overview:** Leave ASP.NET Core Data Protection unconfigured and accept ephemeral per-process keys.
- **Pros:**
  - ✅ Requires no volume mount or master encryption key configuration.
- **Cons:**
  - ❌ Breaks `IDataProtector` payload continuity across container restarts and horizontal replicas and emits startup warnings in non-root containers.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Persisting per-service Data Protection rings on a mounted volume encrypted with AES-256-GCM satisfies `ADR-2494` encryption-at-rest and `ADR-2260` fail-closed startup requirements across all 18 .NET hosts without coupling stateless `gateway` or `designer` containers to PostgreSQL or external secret managers.

## 5. Consequences & Trade-offs

- **Positive Impact:** `IDataProtector` payloads survive container and host restarts across `gateway`, `designer`, and all backend services; cross-service payload replay fails decryption because each host sets a distinct `ApplicationName`; XML key files on disk contain only AES-256-GCM ciphertext; and missing or malformed `CADENCE_DATA_PROTECTION_KEY` values fail startup immediately before `/healthz` reports healthy.
- **Negative Impact / Technical Debt:** Rotating `CADENCE_DATA_PROTECTION_KEY` requires re-encrypting or retiring existing XML key files on the mounted volume, and multi-node deployments running multiple replicas of a service must mount a shared volume at `/var/lib/cadence/dpkeys`.
- **Mitigation Strategy:** Provision local development defaults in `docker/docker-compose.yml`, `.env.example`, `apps/apphost/src/Program.cs`, and `scripts/local_stack_nodocker.sh`, and keep offline test harnesses ephemeral via `StartupValidationFactory`, `UseTestGatewaySecret()`, and `Cadence.OpenApiExporter`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `packages/telemetry`, `packages/testing`, `packages/tooling_core`, `apps/gateway`, `apps/apphost`, `docker/Dockerfile.dotnet`, `docker/docker-compose.yml`, `scripts/local_stack_nodocker.sh`, `.env.example`, `docs/`, `tests/`.
- **Verification Plan:** Verified via `DataProtectionPersistenceTests`, `AppHostModelTests`, `ContainerImagePinTests`, `ArchitectureSentinelTests`, `docker compose -f docker/docker-compose.yml config -q`, and `pnpm cadence check`.

## Amendment (2026-12-01)

Persist and protect each host's key ring. The public Beacon perimeter uses a separate identity and a separate key ring.

See the [Product Taxonomy and Branding ADR](../platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
