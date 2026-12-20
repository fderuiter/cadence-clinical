# ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics: Unified Temporal Value Contracts, Companion Offset/IANA Columns, and Lossless FHIR Precision Mapping

- **ID:** ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics
- **Date:** 2026-12-13
- **Last-Revised:** 2026-12-13
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2446, ADR-2449, ADR-2487, ADR-2507
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/TemporalSemanticsTests.cs, tests/Cadence.UnitTests/Interop/EsourceReconciliationTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelUnambiguousTimePostgresTests.cs, tests/Cadence.IntegrationTests/Interop/EsourceReconciliationPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `CORE-NFR-713` (P0 — Data governance: Unambiguous time), and `PLAT-NFR-708` (P1 — Instant, offset, zone, DST, and date-precision fidelity through import and export), clinical records must preserve unambiguous temporal semantics end-to-end across capture, persistence, schedule computation, EHR/FHIR ingestion, and regulatory exports.

PostgreSQL `timestamptz` stores instants as canonical UTC microseconds and discards the original numeric UTC offset (`-05:00`, `+05:30`, `+05:45`, `+09:00`) and IANA time zone identifier (`America/New_York`, `Asia/Tokyo`, etc.) at write time. Prior to this decision, five parity and data-integrity gaps existed:

1. **Silent offset loss on persistence and export:** `Observation.ObservedAt`, `ObservationRevision.RecordedAt`, `CollectionInstance.OccurredAt`, `Enrollment.StatusSince`, and `EnrollmentStatusPeriod.ValidFrom` were normalized to UTC without retaining the originating offset or IANA time zone, causing CSV, Dataset-JSON, ODM v1.3.2 XML, and Casebook exports to lose source offsets.
2. **Missing persisted site time zone:** `Site` and `StudySite` had no validated IANA `time_zone` column, so `GET /api/v1/kernel/enrollments/{ref}/schedule` defaulted to UTC whenever the optional `time_zone` query parameter was omitted, shifting site-local visit dates across midnight boundaries.
3. **Unchecked DST gaps, folds, and offset mismatches:** `DateTimeValue` and ISO 8601 ingestion did not reject non-existent spring-forward wall times (e.g., `2026-03-08T02:30:00` in `America/New_York`), un-offset fall-back ambiguous wall times (e.g., `2026-11-01T01:30:00` in `America/New_York`), or offsets inconsistent with a declared IANA zone on that date.
4. **ODM v1.3.2 observation vs. receipt time conflation:** ODM export emitted `AuditRecord/DateTimeStamp` (receipt time) without independently emitting `ObservedAt` and `ObservedAtTimeZone` on `ItemData`.
5. **Lossy FHIR eSource date-only coercion:** `FhirObservationMapper` parsed `effectiveDateTime` with `DateTimeOffset.TryParse`, silently coercing date-only FHIR strings (`2026-06-15`) into UTC midnight (`2026-06-15T00:00:00Z`) and dropping source offsets and HL7 FHIR timezone extensions (`http://hl7.org/fhir/StructureDefinition/timezone`).

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 & ALCOA+ Contemporaneous Accuracy):** Observed event time (`ObservedAt`) and server receipt time (`RecordedAt`, from `IClock` / `IGxPClock`) must remain strictly distinct and preserve exact source offset and zone fidelity without fabricating precision.
- **Driver 2 (Zero Hash / Merkle Drift):** Canonical UTC microseconds and existing `ADR-2446` / `ADR-2449` cryptographic content hashes, electronic signatures, and Merkle audit chains must remain bit-for-bit invariant for existing rows.
- **Driver 3 (Backward-Compatible Wire & Export Contracts):** SAS and R export scripts expect the existing 25-column CSV and Dataset-JSON schemas; additive nullable columns and offset-preserving ISO 8601 strings maintain 100% backward compatibility.
- **Driver 4 (Fail-Closed Temporal Validation):** Invalid IANA zones, DST spring-forward gaps, un-offset DST fall-back ambiguities, and mismatched `(offset, zone)` pairs must fail closed at ingestion and domain boundaries.

## 3. Options Considered

### Option 1: Store raw ISO 8601 strings in `text` columns instead of `timestamptz`

- **Overview:** Replace `timestamptz` columns with raw ISO 8601 strings to preserve offsets and partial dates in a single column.
- **Pros:**
  - ✅ Preserves exact wire text in one column.
- **Cons:**
  - ❌ Breaks PostgreSQL temporal indexing, bitemporal `tstzrange` queries, and canonical UTC ordering across mixed offsets.
  - ❌ Destroys `ADR-2446` / `ADR-2449` canonical UTC hashing compatibility and requires disruptive table rewrites.

### Option 2: Unified `ClinicalInstant` & `TemporalValidator` in `Cadence.Kernel.Abstractions`, additive nullable companion offset/IANA columns, and lossless FHIR precision mapping (Selected)

- **Overview:** Keep canonical UTC `timestamptz` columns for indexing, bitemporal range queries, and deterministic `ADR-2446`/`ADR-2449` hashing, while adding nullable companion `*_offset_minutes` (`smallint`) and `*_time_zone` (`varchar(64)`) columns to Kernel persistence (`Site`, `StudySite`, `Enrollment`, `EnrollmentStatusPeriod`, `CollectionInstance`, `Observation`, `ObservationRevision`) and lossless precision columns (`SourceTimestamp` nullable + `SourceTimestampRaw`, `SourceTimestampPrecision`, `SourceOffsetMinutes`, `SourceTimeZone`) to Interop `EhrReconciliationCandidateRecord`. Centralize IANA/DST/ISO parsing in `ClinicalInstant` and `TemporalValidator` in `Cadence.Kernel.Abstractions`.
- **Pros:**
  - ✅ Zero-downtime, purely additive EF Core migrations on PostgreSQL 18 (`AddTemporalOffsetAndTimeZoneColumns` and `AddLosslessFhirTemporalColumns`).
  - ✅ Preserves canonical UTC indexing, bitemporal queries, and `ADR-2446`/`ADR-2449` canonical hashes without drift.
  - ✅ Unifies IANA timezone validation, DST gap/fold detection, and ISO 8601 precision parsing across both Kernel and Interop without introducing cross-service dependencies.
  - ✅ Preserves exact CSV and Dataset-JSON column layouts for SAS/R bundles while emitting offset-qualified ISO 8601 instants and adding `cadence:ObservedAt` / `cadence:ObservedAtTimeZone` in ODM v1.3.2 XML.
- **Cons:**
  - ❌ Historical rows written prior to migration have `null` companion offset/timezone columns and fall back cleanly to UTC (`+00:00`) on read/export.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Companion `smallint` offset and `varchar(64)` IANA columns paired with canonical UTC `timestamptz` columns satisfy every `CORE-NFR-713` and `PLAT-NFR-708` invariant while keeping PostgreSQL temporal indexing, bitemporal range queries, SAS/R export schemas, and Part 11 content hashes 100% intact.

### Key Invariants

1. **Temporal Validation (`Cadence.Kernel.Time.TemporalValidator` & `ClinicalInstant`):**
   - Full timestamps (`Hour`, `Minute`, `Second`) require an explicit UTC offset (`Z` or `±HH:MM`) unless a valid IANA time zone resolves an unambiguous local wall time; DST spring-forward gaps and un-offset fall-back folds are rejected fail-closed.
   - Offset + IANA zone pairs are verified against `TimeZoneInfo.GetUtcOffset(utcInstant)` for historical and current DST rules (including half-hour `+05:30` and 45-minute `+05:45` offsets).
   - Partial dates (`Year`, `Month`, `Day`) never fabricate a time-of-day or coerce to UTC midnight.
2. **Site-Local Schedule Precedence (`KernelReadEndpoints.GetEnrollmentScheduleAsync`):**
   - Resolves the calendar timezone in strict precedence order: explicit `time_zone` query parameter → persisted `StudySite.TimeZone` / `Site.TimeZone` → `Enrollment.StatusSinceTimeZone` → preserved `Enrollment.StatusSinceOffsetMinutes` → UTC fallback.
3. **Multi-Format Exports (`KernelExportStreamer` & `KernelExportEndpoints`):**
   - CSV, Dataset-JSON, ODM v1.3.2 XML, and Casebook JSON/HTML/PDF reconstruct instants using `ClinicalInstant.FormatInstantWithOffset` / `ClinicalInstant.ToDateTimeOffset`.
   - ODM v1.3.2 XML emits `cadence:ObservedAt` and `cadence:ObservedAtTimeZone` on `ItemData` independently of `AuditRecord/DateTimeStamp` and `cadence:Revision/@RecordedAt`.
4. **Lossless FHIR eSource Ingestion (`FhirObservationMapper` & `EhrReconciliationCandidateRecord`):**
   - Date-only `effectiveDateTime` values persist `SourceTimestamp = null`, `SourceTimestampRaw = "YYYY-MM-DD"`, `SourceTimestampPrecision = "Day"`.
   - Offset-qualified instants persist canonical UTC in `SourceTimestamp`, original offset in `SourceOffsetMinutes`, raw ISO string in `SourceTimestampRaw`, and optional HL7 FHIR timezone extension (`http://hl7.org/fhir/StructureDefinition/timezone`) in `SourceTimeZone`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Unambiguous clinical time is now enforced uniformly across Kernel capture, PostgreSQL 18 persistence, site-local schedule projection, multi-format regulatory exports, and FHIR eSource ingestion, closing `CORE-NFR-713` (4/4) and `PLAT-NFR-708` (7/7).
- **Negative Impact / Technical Debt:** Legacy rows created before the additive migrations have `null` companion offset/timezone metadata and render in canonical UTC (`+00:00`) when exported.
- **Mitigation Strategy:** All new writes populate `*_offset_minutes` and `*_time_zone` automatically through domain factories and command handlers; `Site` and `StudySite` IANA timezones can be populated via `RegisterSite` / `LinkSiteToStudy` / `SetTimeZone` for existing studies. A zone change that would move the effective calendar of a study site that already has a recorded visit (an opened eCRF form or a recorded observation) is refused with `K.Study.TimeZoneFixedByRecordedVisits`, so the zone has to be set before the first visit is recorded there.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Kernel.Domain`, `packages/kernel/src/Cadence.Kernel.Application`, `packages/kernel/src/Cadence.Kernel.Persistence`, `packages/kernel/src/Cadence.Kernel.Api`, `apps/interop/src`.
- **Verification Plan:**
  - Unit tests (`tests/Cadence.UnitTests/Kernel/TemporalSemanticsTests.cs`, `tests/Cadence.UnitTests/Interop/EsourceReconciliationTests.cs`): DST spring-forward gaps, fall-back folds (un-offset rejected, explicit `-04:00`/`-05:00` distinct), historical/non-whole-hour offsets (`-05:00`, `+05:30`, `+05:45`, `+09:00`), date-only precision preservation without UTC midnight coercion, `DateTimeValue` JSON wire shape, FHIR timezone extension extraction, and `ADR-2446`/`ADR-2449` content-hash invariance.
  - Live PostgreSQL 18 integration tests (`tests/Cadence.IntegrationTests/Kernel/KernelUnambiguousTimePostgresTests.cs`, `tests/Cadence.IntegrationTests/Interop/EsourceReconciliationPostgresTests.cs`): additive EF Core migration application, RLS-scoped persistence round-trip, site-local schedule precedence without `time_zone` query param, offset-preserving CSV/Dataset-JSON/ODM XML/Casebook JSON/HTML/PDF exports through `Cadence.Kernel.Host`, and lossless FHIR bundle ingestion on PostgreSQL 18.
  - Architecture tests (`tests/architecture/Cadence.Architecture.Tests.csproj`, `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`): 500-line sentinel, `LegacyRatchetTests` (0/0/0), `IClock` enforcement, and zero `PendingModelChangesWarning`.
