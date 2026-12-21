# ADR-KERNEL-20261221-terminology-binding-codelist-subsets-and-cdisc-mapping: Protocol Codelist Subsets on TerminologyBinding and Fail-Closed CDISC Terminology Governance

- **ID:** ADR-KERNEL-20261221-terminology-binding-codelist-subsets-and-cdisc-mapping
- **Date:** 2026-12-21
- **Last-Revised:** 2026-12-21
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Blueprint
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261220-blueprint-terminology-registration-lifecycle
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Protocol/ProtocolDesignTests.cs, tests/Cadence.UnitTests/Kernel/ObservationValueTests.cs, tests/Cadence.UnitTests/Packages/UsdmDesignImporterTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.UnitTests/BlueprintTerminologyStagingTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests/BlueprintTerminologyLifecyclePostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

During the `CAD-3262` pilot rerun of the unmodified CDISC USDM v4 fixture (`tests/fixtures/usdm/cdisc_usdm4_full_1.json`) against registered CDISC SDTM CT `2024-09-27`, two compounding defects caused compilation to fail closed and revealed a Core Kernel contract gap:

1. **BC concept code treated as codelist code:** `UsdmDesignReader` populated `ProtocolTerminologyCandidate.CodelistCode` from the Biomedical Concept property's NCI concept code (`C28421` for Sex) and fell back to the property name or identifier. SDTM CT `2024-09-27` contains no codelist `C28421` (Sex is codelist `C66731`), and term-membership matching is ambiguous because `C16576` (Female) and `C20197` (Male) co-occur in multiple SDTM codelists (`C66731`, `C66732`, `C209287`).
2. **No protocol-level codelist subset enforcement:** `BlueprintStandardTerminologyResolver.EntriesMatch` required exact cardinality equality with the registered codelist, rejecting protocols that lawfully restrict a CDISC codelist to a subset (for example, allowing only `Male` `C20197` and `Female` `C16576` out of `C66731`'s four terms). Meanwhile, Core Kernel's `TerminologyBinding(CodeSystemVersionId, Codelist)` could only express a whole code-system version or an entire codelist, leaving Core Kernel unable to reject out-of-subset codes (`Unknown` `C17998`, `Intersex` `C45908`) during observation capture.
3. **Unrestricted CDISC CT bindings and future-dated sponsor codelists:** Blueprint previously permitted codelist-less bindings on standard terminologies including CDISC CT when no entries were supplied, and silently clamped future-dated sponsor codelist version labels to the compile date rather than failing closed.

## 2. Decision Drivers & Constraints

- **Authoritative Terminology & Fail-Closed Resolution (`PRD-DDF-001`, `K-SEM-1`, `K-TRUTH-1`):** Every CDISC CT binding must identify a real registered CDISC codelist without guessing by term membership or fabricating codelist codes from Biomedical Concept concept codes, names, or IDs.
- **Protocol Subset Enforcement on Capture (`PRD-MDR-001`, `K-FACT-3`, `K-PROT-2`):** When a protocol restricts a registered CDISC codelist to a subset, Core Kernel must enforce both registered codelist membership and protocol subset membership on capture (`RecordCollectedValues`, `CorrectObservation`) and filter hydrated codelist options accordingly.
- **Additive Backward-Compatible Kernel Contract:** Existing `ProtocolDesign` JSON documents without subset restrictions must deserialize and validate identically with zero breaking changes.
- **Deterministic GxP Time Governance (`PRD-SYS-001`):** Compile-time date checks for sponsor codelist version labels must derive the compile date from `IClock` / `IGxPClock` and never raw system clocks.

## 3. Options Considered

### Option 1: Stage protocol subsets as synthetic sponsor-local codelists in Core Kernel

- **Overview:** When a protocol uses a subset of a CDISC codelist, stage a new sponsor-local `CodeSystemVersion` under `urn:cadence:terminology:protocol-codelists` containing only the subset entries.
- **Pros:**
  - Requires no change to `TerminologyBinding`.
- **Cons:**
  - Loses traceability to the authoritative CDISC CT release and real codelist (`C66731`), violating `K-TRUTH-1` and SDTM lineage.
  - Duplicates standard terminology content across tenant registries.

### Option 2: Additive `AllowedCodes` on `TerminologyBinding` with pinned CDISC mapping and fail-closed Blueprint guards (Selected)

- **Overview:**
  1. **Additive Kernel contract (`TerminologyBinding.AllowedCodes`):** Extend `TerminologyBinding(CodeSystemVersionId, Codelist = null, AllowedCodes = null)` with an optional `IReadOnlyList<string>? AllowedCodes` property (omitted from JSON when `null`, preserving wire compatibility). `ProtocolDesignDocument.Read` validates that `AllowedCodes`, when present, requires a non-empty `Codelist`, is non-empty, contains no null, blank, or duplicate codes, and is sorted in canonical ordinal order (`StringComparer.Ordinal`). Core Kernel's `ProtocolTerminologySubsetCheck` (`IProtocolSubmissionCheck`) verifies at `SubmitProtocolVersionForReview` that every code in `AllowedCodes` is a member of the bound codelist in `IConceptRegistry` (failing closed otherwise). `CollectionItem.Admits` enforces `Terminology.AllowsCode(coded.Code)` alongside Core Kernel's existing `IConceptRegistry.GetGroupAsync` codelist membership check, so both `RecordCollectedValues` and `CorrectObservation` reject codes outside the protocol subset as well as codes outside the registered codelist. Hydrated `CodelistOptionView` projections filter to `AllowedCodes` when set.
  2. **Pinned CDISC BC-to-codelist mapping & concept-code-first sponsor-local codelist naming:** `UsdmDesignReader` stops using BC property concept codes, property names, or property IDs as `CodelistCode` and instead supplies `BiomedicalConceptCode`, `PropertyCode`, and `PropertyName` on `ProtocolTerminologyCandidate`. For CDISC CT, Blueprint resolves codelists exclusively from a pinned CDISC-sourced mapping table (`SDTM v2.1` / `SDTMIG v3.4` / `CDASHIG v2.3` / CDISC Glossary CT `2024-09-27`; e.g., `DM.SEX` -> `C66731`), falling back from an unmapped property concept code to SDTM variable/property name lookup while failing closed (`422 BLUEPRINT.TERMINOLOGY_UNREGISTERED`) when neither resolves (no membership matching), and records the applied mapping in compilation import notes. For sponsor-local USDM codelists (non-standard URIs), Blueprint preserves pre-merge concept-code-first naming precedence (`PropertyCode` first, then `PropertyName`, then `SourceKey`/id) so protocols promoted prior to `#6728` keep compatible sponsor-local codelist names and content-addressed version identifiers across amendments and corrections.
  3. **No codelist on CDISC CT and NCI Thesaurus (`NCIt`) vs. dictionary terminologies:** Blueprint refuses both CDISC CT and NCI Thesaurus (`NCIt` / `KnownCodeSystems.NciThesaurus`) bindings without a codelist at compile time (`422 BLUEPRINT.TERMINOLOGY_UNREGISTERED`), while continuing to allow dictionary terminologies (`MedDRA`, `WHODrug`, etc.) to bind to the whole release without a codelist.
  4. **Future dates on sponsor codelists:** Blueprint refuses any sponsor codelist whose version label parses as a calendar date after the `IClock` / `IGxPClock` compile date (`422 BLUEPRINT.TERMINOLOGY_INVALID`).
- **Pros:**
  - Retains the real registered CDISC `CodeSystemVersionId` and `Codelist` (`C66731`) while enforcing exact protocol subset restrictions in Core Kernel.
  - Zero breaking changes for existing `ProtocolDesign` JSON documents (`DefaultIgnoreCondition.WhenWritingNull`).
  - Eliminates ambiguous term-membership guessing and future-dated sponsor codelist release dates fail-closed.
- **Cons:**
  - Additional CDISC Biomedical Concept properties require explicit entries in `CdiscBiomedicalConceptCodelistMap` sourced from CDISC standards before they can bind without an explicit codelist.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 preserves authoritative CDISC CT provenance (`K-SEM-1`, `K-TRUTH-1`), enforces protocol-level codelist subsets directly in Core Kernel capture paths without breaking existing protocol contracts, and closes all four terminology governance gaps approved in `CAD-3262`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Unmodified CDISC USDM v4 protocols restricting CDISC codelists (such as `Sex` restricted to `Male` `C20197` and `Female` `C16576` from `C66731`) compile cleanly against registered SDTM CT packages, emit auditable mapping import notes, promote cleanly to Core Kernel, and enforce subset restrictions at capture time.
- **Negative Impact / Technical Debt:** Protocols referencing unmapped CDISC BC properties without an explicit codelist will fail closed until the CDISC-sourced mapping is added to `CdiscBiomedicalConceptCodelistMap`.
- **Mitigation Strategy:** Keep `CdiscBiomedicalConceptCodelistMap` strictly sourced from pinned CDISC `SDTMIG` / `CDASHIG` artifacts in `packages/kernel/src/Cadence.Standards/Seed/` and `docs/CDISC/Library/`, and record every applied mapping in compilation import notes for full traceability.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Kernel.Persistence`, `packages/ddf/src`, `products/blueprint/Cadence.Products.Blueprint`, `tests/Cadence.UnitTests`, `products/blueprint/tests/Cadence.Products.Blueprint.UnitTests`, `products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests`.
- **Verification Plan:**
  - Unit tests verifying `TerminologyBinding.AllowedCodes` JSON round-trip, value equality, structural validation, and `CollectionItem.Admits` subset rejection.
  - Unit tests verifying `UsdmDesignReader` stops fabricating `CodelistCode` and forwards resolution import notes.
  - Blueprint unit and live PostgreSQL 18 integration tests verifying all four rules, including unmodified `tests/fixtures/usdm/cdisc_usdm4_full_1.json` compiled against SDTM CT `2024-09-27` (`C66731`), promoted to Core Kernel, and enforced on `RecordCollectedValues` and `CorrectObservation`.
  - ADR register dry-run (`node scripts/generate-adr-register.mjs --dry-run`), solution build with zero warnings, architecture tests, and sentinel checks (`check openapi`, `check schema-doc`, `dotnet format`).
