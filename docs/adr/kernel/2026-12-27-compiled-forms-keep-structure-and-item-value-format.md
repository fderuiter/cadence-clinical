# ADR-KERNEL-20261227-compiled-forms-keep-structure-and-item-value-format: Compiled Forms Keep Their Structure, and Collection Items State a Value Format

- **ID:** ADR-KERNEL-20261227-compiled-forms-keep-structure-and-item-value-format
- **Date:** 2026-12-27
- **Last-Revised:** 2026-12-27
- **Status:** Proposed
- **Category:** kernel
- **Scope:** Core, Blueprint
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2623, ADR-KERNEL-20261221-terminology-binding-codelist-subsets-and-cdisc-mapping
- **Enforced-By:** tests/Cadence.UnitTests/Packages/ProtocolFormCompilerTests.cs, tests/Cadence.UnitTests/Kernel/Protocol/ProtocolDesignTests.cs, tests/Cadence.UnitTests/Kernel/ObservationValueTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.UnitTests/BlueprintFormFieldMappingExpectationsTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests/BlueprintTerminologyLifecyclePostgresTests.CompiledForms.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`ProtocolFormCompiler` turned a `ProtocolDesign` into one flat form. The design knew that an item was required, that
Sex takes two codes of `C66731`, and which form each item belongs to. The compiled OpenRosa, ODM and DDF-IR did not
say so, and nothing reported the difference (CAD-3358).

Two source facts were lost one step earlier. USDM and ODM `integer` became a `Quantity` and `date` became a
`DateTime`, so ARC-01's whole-number score compiled as a decimal and capture accepted `82.5`.

## 2. Decision Drivers & Constraints

- **No silent loss (`PRD-DDF-001`, `K-TRUTH-1`):** the compiled form carries what the design states, or a note says what it leaves out.
- **Values stay as ADR-2623 typed them:** a whole number is a quantity and a date is a date and time value.
- **Additive contract:** designs written before this change read the same and keep their content hash.
- **Portable artifacts:** a compiled form names a code system by URI and release, never by a tenant's internal id.

## 3. Options Considered

### Option 1: New observation value kinds for integers and dates

- **Pros:**
  - ✅ The kind alone states the limit.
- **Cons:**
  - ❌ Changes the stored value, the event, the API, the SDTM projection and the web client for a limit on entry.

### Option 2: An optional value format on `CollectionItem`, and one compiled package that holds several forms (Selected)

- **Overview:** `CollectionItem.Format` is `WholeNumber` or `Date` and refines the item's value kind. The compiled
  package keeps one snapshot per protocol version and gives each collection specification a form inside it.
- **Pros:**
  - ✅ One nullable field, left out of the JSON when unset, and no migration.
  - ✅ The snapshot key, the event and the download endpoints stay as they are.
- **Cons:**
  - ❌ A reader that wants one form takes it from the package.

### Option 3: One snapshot per form

- **Pros:**
  - ✅ Each form has its own hash.
- **Cons:**
  - ❌ Changes the snapshot table, the publication event and the compile response, for no reader that needs it today.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** It keeps every stated fact with the smallest change to the kernel contract.

1. `CollectionItem.Format` must refine the item's kind: `WholeNumber` a `Quantity`, `Date` a `DateTime`. Both importers
   set it. A datatype with no place in the design, such as `time`, gets an import note.
2. `CollectionItem.Admits` refuses a fraction for a `WholeNumber` item, on first entry and on correction. `Date` shapes
   the compiled form only: capture still accepts every precision of a `DateTimeValue`.
3. Each specification with items compiles to a labelled OpenRosa group (`/data/{form}/{item}`), an ODM `FormDef` with
   its `ItemGroupDef`, and a `forms` entry in the DDF-IR. Repeating specifications repeat.
4. Required items get `required="true()"` and `Mandatory="Yes"`.
5. A coded item becomes a `select1` and an ODM `CodeList` with the allowed codes, their registered labels, and the code
   system, release and codelist they come from.
6. `CompiledProtocolForm.Notes` lists what is left out: a form without items, a code that is not in its codelist or has
   no registered label, and a binding whose codes are not listed. The notes are stored in the DDF-IR, and Blueprint adds them to its import notes.
7. Approval compiles with the tenant's Concept Registry, which its handler requires, so the stored form hash is the one
   the Blueprint build showed.

## 5. Consequences & Trade-offs

- **Positive Impact:** the compiled form, its ODM and the capture path agree on what a field takes.
- **Negative Impact / Technical Debt:** every compiled form hash changes, and so does the design hash of a protocol
  that has integer or date items. Item paths in the XForm gain the form's name. Stored snapshots are not rewritten.
- **Mitigation Strategy:** compile a draft again to get the new forms. Approved versions keep the snapshot they were
  approved with, and a rebuild of the same source reaches them only as an amended version.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`,
  `packages/kernel/src/Cadence.Kernel.Application`, `packages/ddf`, `products/blueprint/Cadence.Products.Blueprint`.
- **Verification Plan:** unit tests for the compiler, both importers, the design document and `Admits`, compile tests of
  `cdisc_usdm4_full_1.json` and `ARC-01-v2.json` through Blueprint, and PostgreSQL tests that capture refuses an empty
  required value, a code outside the codelist, and `82.5` for a whole number.
