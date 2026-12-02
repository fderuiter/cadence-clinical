# Cadence.Testing

Shared test infrastructure for the .NET test projects.

## Project

- Project: `packages/testing/src/Cadence.Testing.csproj` (assembly `Cadence.Testing`).
- `Cadence.Testing`: `GxPRequirementAttribute` (requirement traceability on tests), `KernelRuleAttribute` (the kernel rule a test method proves, checked by `KernelRuleCoverageTests`; see [docs/TESTING.md](../../docs/TESTING.md#linking-a-test-to-a-kernel-rule)) and `InMemoryRepository<TEntity, TId>` for aggregates derived from `Cadence.Core.Domain.AggregateRoot<TId>`.
- `Cadence.Testing.Security`: `TestSecurityContext` (test gateway secret, `DataProtectionKeyBase64` / `AlternateDataProtectionKeyBase64`, `CreateHmacHeaders`, `CreatePrincipal`, and a `GatewaySigningHandler` that signs `HttpClient` requests like the gateway; test identities carry the tenant code `TenantCode`, and a test of a caller without a tenant uses `identity with { TenantId = null }`), `SignedClientExtensions` (`UseTestGatewaySecret` with ephemeral in-memory Data Protection, and `UsePersistentDataProtection` for volume persistence and startup-validation tests). `TestFieldProtection`: test-only `FIELD_ENCRYPTION_KEY` / `FIELD_LOOKUP_HASH_KEY` values, a second encryption key for wrong-key tests, ready-made `IFieldEncryptor` / `ILookupHasher` instances, and `UseTestFieldProtectionKeys()` for `WebApplicationFactory` hosts.
- `Cadence.Testing.Persistence`: `StoredRowReader` reads table rows as stored (bypassing EF Core value converters), to assert that encrypted or hashed columns never hold plaintext. `PostgresTestImage` names the one PostgreSQL major and digest-pinned image every database fixture, CI and docker compose run, and refuses a server of another major ([ADR-2533](../../docs/adr/2026-10-19-tests-ci-and-compose-run-one-pinned-postgresql-major.md)). `DockerPostgresContainer` launches ephemeral digest-pinned PostgreSQL 18 containers via the `docker` CLI, probes readiness with `NpgsqlConnection`, and removes them on disposal.
- `Cadence.Testing.Time`: `FakeClock` implementing the kernel `IClock`.
- `Cadence.Testing.Hosting`: `TestHostSettings` (a never-opened PostgreSQL connection string for test hosts) and `StartupValidationFactory<TEntryPoint>`, which defaults Data Protection to ephemeral in-memory keys (`DataProtection:UseEphemeralKeys=true`), builds a service's real host without starting it, and runs its `ValidateOnStart` checks on the test thread, so refused configuration is asserted without writing to host disk or hitting the `WebApplicationFactory` startup race (see [docs/TESTING.md](../../docs/TESTING.md)).
- `Cadence.Testing.GoldenMaster`: `GoldenMasterScenario`, `GoldenMasterFixtureLoader`, `GoldenMasterAssert`.
- There are no entity factories (such as `SubjectFactory`) in this package.
- Time (K-TIME-3): the project bans `DateTime.Now/UtcNow`. `TestSecurityContext` signs at `SystemClock.Instance.UtcNow` unless the test passes a time.

## Key dependencies

- Project references: `Cadence.Core.Domain`, `Cadence.Security`, `Cadence.Kernel.Abstractions`.
- Packages: `Npgsql`, `NSubstitute`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.EntityFrameworkCore`.

## Referenced by

`tests/Cadence.UnitTests/Cadence.UnitTests.csproj`, `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`, `tests/Cadence.E2ETests/Cadence.E2ETests.csproj`.

## Tests

No tests target this package directly; it is exercised by every test project that references it.
