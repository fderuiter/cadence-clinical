# ARC-01 | Synthetic device study rehearsal

**Candidate package 1.1 · internal engineering only.** Open UAT.csv for the 36 live acceptance cases. Every product result starts at NOT RUN. The example uses fictional records, arbitrary test values and sponsor-local terminology. No patient use, real device, regulatory submission or product acceptance is implied.

## Checks

The repository check is `Arc01PackageTests` in `tests/Cadence.UnitTests/Packages`. It pins the SHA-256 of every file
listed in SHA256SUMS, imports both wrappers with Cadence's USDM importer, compares the result with fields.csv and
cases.json, and runs `arc01-edit-checks.rulepack.json` through the kernel rule evaluator against the edit vectors in
cases.json.

```sh
dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter "FullyQualifiedName~Arc01PackageTests"
```

The Python generator and offline checks that produced this package (build.py, verify.py, test_contract.py and
prepare_test.py) are kept outside the repository, because Python is retired here. verification.txt records their
results for this version. Generated data alone cannot validate its own clinical meaning.

## What to use

| File | Purpose |
| --- | --- |
| ARC-01-v1.json | Standalone USDM 4.0.0 input with nonempty medicalDevices |
| ARC-01-v2.json | Separate successor input for amendment comparison |
| fields.csv | Form dictionary, datatypes, choices, required flags and source-to-item IDs |
| cases.json | Expected schedule, synthetic assignments, edit vectors and decision examples |
| capture.json | 28 form payload examples, independent of the API transport format |
| device.csv | External source replay, correction and conflict examples. Strip expected before ingesting. |
| UAT.csv | Review worksheet with proposed clean-room and Linear traceability |
| arc01-edit-checks.rulepack.json | EC01–EC07 as a kernel RulePack (authority Study, stage Collection) |
| verification.txt | Actual offline results and run limits |
| SHA256SUMS | Distribution integrity manifest, not a clinical signature |

Only the two USDM wrappers are protocol inputs, and the rule pack is the edit-check input. The other files define operating expectations and examples. The rule pack still has to be drafted, released and pinned for a study before it runs; the files here are not registered Cadence rule packs, credentials, signatures, approvals, API requests or clinical exports. The synthetic schedule represents two runs. Start with v1 only, then rehearse the mixed-version cases in a separate environment after a supported amendment. Never import v2 globally over v1 or reinterpret v1 records.

## Protocol and clinical assumptions

ARC-01 is a fictional prospective, two-site, single-arm recording study. A simulated external sensor, ARC-P1 (model SIM-ARC-P1, hardware H1, software S1), produces an arbitrary integer signal from 0 through 100 points. The aim is to test capture completeness. The example endpoint is the fraction of applied participants with a reconciled, in-window E4 result. Both example records qualify after all expected corrections and exception reviews. An empty denominator is unevaluable. Scores have no clinical interpretation. No real UDI, manufacturer identifier or device classification is asserted.

Enrollment requires documented synthetic consent and confirmed eligibility. Exclude prior assignment to another active participant. East owns P-01 and SIM-101. West owns P-02 and SIM-202. Device model is distinct from serial, lot, custody and source measurement. The version-level medical device and the intervention share a model designation. The link between them is prose only, in the intervention description; no USDM field connects them. Do not infer that the importer preserves their association. Check the persisted design or document the loss. A separate consent workflow, inventory transactions and safety reporting remain outside this fixture.

| Encounter | Nominal day | Window | Forms |
| --- | ---: | --- | --- |
| E1 Screening | −7 | ±3 | SCR |
| E2 Application | 1 | fixed | USE, OBS, DEF, AE |
| E3 Day 7 | 7 | ±1 | OBS, DEF, AE |
| E4 Day 30 | 30 | ±3 in v1, ±2 in v2 | OBS, DEF, AE |
| E5 Closeout | 90 | ±7 | DEF, AE, END |

Use site-local calendar dates in America/Chicago. E2 is 2027-01-01, day 1. There is no day zero. Windows are inclusive. East adopts v2 for newly opened visits on 2027-01-20 local midnight (2027-01-20T00:00:00-06:00, activationInstant in cases.json) after all required reviews. Set each site's time zone (America/Chicago for both) before its first visit. A record opened at East on 2027-01-19 23:30 local binds v1. West stays on v1. This is a proposed test policy. Old records, open drafts and approvals need explicit binding and current authority checks. No silent reassignment. East E4 requires QUALITY. West's Feb 2 visit is day 33 and fits v1 only. E3 remains a v1 historical control at both sites.

## Collection and discrepancy policy

Requiredness in fields.csv describes unconditional collection when a form applies. Use the additional conditions below as externally reviewed expectations. Confirm that the intended rule exists in the deployed configuration before relying on an outcome. A missing execution path is a gap. Do not silently synthesize new production rules.

| Rule | Expectation |
| --- | --- |
| EC01 | OBS.SIGNAL must be an integer in [0,100]. Missing, Boolean and out-of-range inputs fail. |
| EC02 | OBS.MODE MANUAL needs a nonblank REASON. |
| EC03 | DEF_YN Y needs DEF_KIND and DEF_ACTION. Retain deficiency identity even if no event occurs. |
| EC04 | AE_YN Y needs term, onset, seriousness and relationship. UNKNOWN is explicit. Clinical assessment belongs to an authorized person. |
| EC05 | REPEAT requires review, ACCEPT clears the quality condition. v1 has no such field. A blank v2 OBS.QUALITY is caught by the item's required flag in v2, as a missing required item, not by EC05. |
| EC06 | For an applied unit verify model SIM-ARC-P1, serial and lot against the unit assigned at the recorded site (EAST: SIM-101, SIM-L1; WEST: SIM-202, SIM-L2). Reject identity conflicts. |
| EC07 | CONSENT and ELIG must both be Y before proceeding to application. Preserve reason and prior evidence for screening failures. |

arc01-edit-checks.rulepack.json holds these rules in executable form. Each rule's dataset is a form code and its
variables are the item IDs in fields.csv (for example `OBS.BC_SIGNAL`). EC07 runs on the USE form and reads the SCR
form on the same enrollment. Like every Cadence edit check, they run after the save and raise findings and automated
queries; they never refuse a save, and Folio may block form completion while a fatal finding is open (kernel spec
10.2). The rule language has no whole-number test, so a non-integer SIGNAL inside 0 to 100 passes EC01.
EC06 trusts the site code typed on the USE form. It can't see the enrollment's actual site, so a wrong site code
typed together with the other site's unit passes; a wrong site code with the participant's own unit fires.
`Arc01PackageTests` shows both cases. This is accepted for the synthetic study (decision of 25 Dec 2026).

For the query rehearsal use P-01 E4 and an explicitly configured queryable range check. Start at 82, change to 101 with reason “synthetic transcription exercise”, then correct to 82 after checking the revised feed. An answered manual query still requires DM disposition. Capture actual policy separately if the system rejects the invalid save. Never bypass validation to force the example. Preserve revisions, timestamps, role, reason, rule version and retry identity. Verify post-correction source review and any renewed attestation before lock.

For the external feed use source and revision as the replay key within the study. Verify participant, site, serial and visit before association. Preserve A3 revision 1, reconcile revision 2 and reject older or conflicting repeats. Never let a source file silently overwrite an eCRF. Quarantined rows and conflicts need explicit authorized disposition even when six observations match. Negative scenarios should use isolated copies so unresolved test rows cannot contaminate the positive lock rehearsal.

## Lock and independent reconstruction

Select a supported scope and blocker. Candidate A has the open query. Candidate B has corrected data pending review. In a separate stale-decision test, review B and then change a value. Approval for B must not authorize the replacement. Candidate C represents fully reconciled, reviewed and appropriately attested data. Test both denial and authorized lock. Prove protection through the UI and supported write paths after a reload. Never change a production policy for this rehearsal.

Preserve the locked snapshot and definition versions, original and amended terms, source receipts, clinical revisions, query dispositions, required verification, authorized exceptions, approval and lock events, stable export manifest, build provenance and validation limits. Export twice, compare stable clinical payloads and document volatile fields. Supply the bundle to a second reviewer without database access. They should identify the original and corrected values, governing version, actors, reasons, blocker, clearance, candidate identity, approving authority and evidence integrity. Record missing links as failures or gaps. No example in this distribution represents a completed clinical lock.

## Backed integration

Version 1.0 shipped prepare_test.py, which generated an integration test in a disposable checkout. Its assertions
checked only form and activity IDs. `Arc01PackageTests` now covers the import checks in the repository, including the
device import note. A backed run, with a disposable PostgreSQL 18 database and supported terminology and rule-pack
registration, belongs to the CAD-3260 pilot children. Never point a test at live data. Record the first failing stage,
exact revision, fixture hash and logs without credentials.

## Provenance and limits

- [Clean-room journeys](https://github.com/fderuiter/cadence-clinical/blob/ae3366d3d7cdcf5325b706e6713170925d60fcf9/docs/clean-room-baseline/03-master-spec/03-master-trial-journeys.md) supply the East/West pattern. Workflow identifiers in UAT.csv are proposed verification links. ARC-01, its signal policy, dates and study records are new synthetic design choices.
- [Cadence reader](https://github.com/fderuiter/cadence-clinical/blob/ae3366d3d7cdcf5325b706e6713170925d60fcf9/packages/ddf/src/UsdmDesignReader.cs) selects one design and reads collection items via activity and biomedical concept IDs. Explicitly inspect loss of medicalDevices, rules and terminology during conversion. Sponsor codes are local. No CDISC controlled terminology certification is implied.
- [CDISC Python model](https://github.com/cdisc-org/usdm/tree/1d47f7686d0174f6cd193dada1a6effb6e52213d/src/usdm_model) supplied the structure. usdm.schema.json was generated using Wrapper.model_json_schema() with Pydantic 2.13.4. See LICENSE-CDISC.txt. This is a structural snapshot, not a complete CDISC conformance or CORE execution.
- The original SCOPE1 sample and its golden output remain unchanged. Do not substitute ARC-01 into CAD-3262. The case mapping suggests future reuse and grants no dispatch or acceptance authority.
- Version 1.0 (archive SHA-256 9764d9a0d4ab0bcf98ee620d679972359f26603bda2c6989fe017bf442ba81ef) was reviewed on CAD-3269. Version 1.1 rebuilds it from the v1.0 files; both wrappers are byte for byte the v1.0 files. usdm.schema.json and LICENSE-CDISC.txt are not carried: the schema was a generated snapshot of the CDISC model, and the CDISC USDM licence is in tests/fixtures/usdm/README.md.

## Changes in 1.1

- Added arc01-edit-checks.rulepack.json, EC01–EC07 as kernel Collection rules (CAD-3265 input, decision on CAD-3269).
- EC06 compares the model with SIM-ARC-P1, the model designation, not ARC-P1, the device name. capture.json changed to match.
- EC05 fires only on REPEAT. A blank v2 QUALITY is a missing required item. The matching edit vector now expects no rule.
- cases.json adds the East activation instant, site time zones and three activation boundary cases.
- device.csv adds a source reused for a different visit (CONFLICT) and a row for a visit with no observation (QUARANTINE).
- UAT.csv adds A04 (activation boundary) and W01 (withdrawal with a queued save), maps the eight unticketed cases to CAD-3352, marks D03 out of the pilot, adds the Assure lock-readiness disposition to L01, and says what "block" means for edit checks in D01 and D02.
- The Python generator and checks moved out of the repository; Arc01PackageTests replaces the generated adapter.
