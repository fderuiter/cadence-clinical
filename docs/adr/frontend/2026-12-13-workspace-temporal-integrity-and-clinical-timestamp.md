# ADR-FRONTEND-20261213-workspace-temporal-integrity-and-clinical-timestamp: Zero-Dependency Workspace Temporal Contract and ClinicalTimestamp Primitive

- **ID:** ADR-FRONTEND-20261213-workspace-temporal-integrity-and-clinical-timestamp
- **Date:** 2026-12-13
- **Last-Revised:** 2026-12-13
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics, ADR-2449, ADR-2623, ADR-2653, ADR-2676
- **Enforced-By:** packages/ui/tests/temporal.spec.ts, apps/web/tests/utils/formatDate.spec.ts, apps/web/tests/api/observationValue.test.ts, apps/web/tests/components/canvas/StudyActivity.spec.ts, apps/web/tests/views/ObservationView.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `WORK-NFR-713` (P0 — Temporal integrity), and `WORK-AMB-713`, Cadence Workspace must preserve the declared temporal meaning of every clinical instant, reduced-precision ISO-8601 date (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`), and wall-clock value across DST transitions and historical offset changes while keeping clinical occurrence time (`Occurred` / `Observed`) strictly distinct from system receipt time (`Recorded`).

Prior to this decision, Workspace surfaces suffered from four temporal integrity defects:

1. **Silent UTC-midnight drift on partial/date-only ISO-8601 strings:** `apps/web/src/utils/formatDate.ts` and clinical console tables passed `YYYY-MM-DD` strings into `new Date(iso).toLocaleDateString()`, causing negative UTC offsets (e.g., `America/Los_Angeles`) to shift clinical dates backward by one day.
2. **Unlabeled browser-local timestamps:** `StudyActivity.vue`, `WorkQueuesPanel.vue`, `ProposalReview.vue`, and `ProposalPlan.vue` called `toLocaleString()` without an explicit IANA timezone label, making audited timestamps ambiguous across site/monitor timezones.
3. **Conflated or missing event vs. receipt times:** `StudyActivity.vue` rendered only `entry.recorded` and omitted `entry.occurred_valid`, `ObservationView.vue` rendered raw unqualified ISO strings without distinguishing `Observed` (with source offset/zone) from `Recorded`, and `KernelObservationRecords` coalesced `lr.recorded_at` with `o.observed_at`.
4. **Missing client-side ISO-8601 reduced-precision and DST validation:** `apps/web/src/api/observationValue.ts` accepted arbitrary text for `dateTime` corrections without checking calendar validity, DST spring-forward gaps, fall-back folds, or historical IANA offset rules.

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 & ALCOA+ Data Integrity):** Every rendered clinical instant must display an explicit IANA timezone label, preserve source offset/zone metadata, and visually separate clinical occurrence time from system receipt time.
- **Driver 2 (Zero Bundle-Budget Regression):** Workspace's SPA bundle must remain strictly `< 250 kB` gzip (`pnpm frontend:bundle`), ruling out heavy third-party timezone libraries (`luxon`, `moment-timezone`, `date-fns-tz`).
- **Driver 3 (Kernel Parity):** Client-side `dateTime` validation must mirror `Cadence.Kernel.Time.TemporalValidator` rules (reduced-precision preservation, DST gap rejection, fall-back fold disambiguation, historical offset checks).
- **Driver 4 (WCAG 2.2 AA Craft):** Timestamp primitives must use semantic `<time :datetime="...">`, `tabular-nums`, `>= 4.5:1` contrast, and zero decorative pill badges or nested card borders.

## 3. Options Considered

### Option 1: Adopt a third-party timezone library (`luxon` or `date-fns-tz`)

- **Overview:** Bundle a third-party date/timezone library into `packages/ui` and `apps/web`.
- **Pros:**
  - ✅ Familiar third-party helper API.
- **Cons:**
  - ❌ Adds `20–45 kB` gzipped to the SPA bundle, eroding the `< 250 kB` gzip budget.
  - ❌ Duplicates ICU tzdata capabilities already built into modern browser/Node `Intl.DateTimeFormat`.

### Option 2: Zero-dependency native `Intl.DateTimeFormat` temporal contract + `ClinicalTimestamp` primitive in `packages/ui` (Selected)

- **Overview:** Implement pure TypeScript lexical ISO-8601 parsing (`formatPartialIsoDate`), explicit IANA instant formatting (`formatClinicalInstant`), and native `Intl.DateTimeFormat`-backed DST/historical validation (`validatePartialIsoDateTime`) in `packages/ui/src/clinical/temporal.ts`, paired with `ClinicalTimestamp.vue` in `packages/ui/src/components/clinical/`. Consolidate `apps/web` formatters (`formatDate.ts`, `observationValue.ts`, `useDomainFormatter.ts`, `assureQualityFormatting.ts`) and priority views onto this shared contract, and expose `ObservedOffsetMinutes` / `ObservedTimeZone` on `KernelObservationResponse` while removing the `COALESCE(lr.recorded_at, o.observed_at)` fallback in `KernelObservationRecords`.
- **Pros:**
  - ✅ Zero third-party npm dependencies (`~2.2 kB` gzipped total), keeping `pnpm frontend:bundle` strictly `< 250 kB` gzip.
  - ✅ Zero off-by-one-day midnight drift on `YYYY`, `YYYY-MM`, and `YYYY-MM-DD` across negative, zero, and positive UTC offsets (`TZ=America/Los_Angeles` and `TZ=Pacific/Kiritimati`).
  - ✅ Consistent explicit IANA timezone display and Event-vs-Receipt separation across Workspace Canvas, AI review panels, Observation detail, and clinical consoles.
- **Cons:**
  - ❌ Relies on runtime ICU tzdata provided by the browser or Node environment for historical IANA rule lookups.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Native `Intl.DateTimeFormat` plus lexical partial-date parsing achieves full `WORK-NFR-713` and `WORK-AMB-713` compliance with zero external dependencies, minimal bundle impact, and exact parity with `ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `WORK-NFR-713` (`6/6` assertions) and resolves the temporal/DST semantics of `WORK-AMB-713` across Cadence Workspace and Kernel Observation HTTP endpoints with verified multi-timezone (`TZ=America/Los_Angeles`, `TZ=Pacific/Kiritimati`) and WCAG 2.2 AA test evidence.
- **Negative Impact / Technical Debt:** Legacy views outside the Workspace priority set may still format non-clinical dates with browser defaults until migrated incrementally to `formatDate` / `ClinicalTimestamp`.
- **Mitigation Strategy:** Export `formatClinicalInstant`, `formatPartialIsoDate`, `validatePartialIsoDateTime`, and `ClinicalTimestamp` from `ui/clinical` and `useDomainFormatter`, and enforce timezone-invariant assertions in Vitest under extreme negative and positive `TZ` offsets.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `packages/kernel/src/Cadence.Kernel.Api`, `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Kernel.Persistence`, `products/folio/Cadence.Products.Folio.Ecrf`.
- **Verification Plan:**
  - `packages/ui/tests/temporal.spec.ts`: lexical partial dates, DST spring-forward gaps, autumn fall-back folds, historical IANA offsets (`Europe/Moscow`, `Asia/Kathmandu`, `Asia/Kolkata`), `ClinicalTimestamp` dual Event/Receipt rendering, and `axe-core` WCAG 2.2 AA compliance under `TZ=America/Los_Angeles` and `TZ=Pacific/Kiritimati`.
  - `apps/web/tests/utils/formatDate.spec.ts`, `apps/web/tests/api/observationValue.test.ts`, `apps/web/tests/composables/useDomainFormatter.spec.ts`, `apps/web/tests/components/canvas/StudyActivity.spec.ts`, `apps/web/tests/views/ObservationView.spec.ts`: multi-timezone rendering and validation checks.
  - `tests/Cadence.UnitTests/Kernel/TemporalSemanticsTests.cs` and `tests/Cadence.IntegrationTests/Kernel/KernelObservationHostPostgresTests.cs`: Kernel HTTP offset/IANA round-trip, `DateTimeValue` DST validation, and `ObservationSdvAlertTarget` event-vs-receipt separation.
