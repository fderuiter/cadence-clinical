# Parity audit procedure

How to assess, prioritize and record a parity ledger row so another reviewer can reproduce it.

This page is written by hand. The generator in `scripts/generate-parity-views.mjs`
does not read or overwrite it. The comparison rubric (`docs/clean-room-baseline/03-master-spec/06-parity-comparison-rubric.md`)
is the normative source for Axis A statuses, the assertion denominator and the
critical-failure rules. This page records the engineering rules that sit beside
the rubric: the Axis B disposition vocabulary, the priority bands, the composite
priority score and the evidence each row must carry.

## Scope of an audit

Work from the checksum-verified baseline and the declared candidate revision.
Record the intended use, supported profiles, applicable obligations, exclusions
and evidence owners. Use the comparison rubric and the
NFR compliance matrix (`docs/clean-room-baseline/03-master-spec/04-master-nfr-compliance-matrix.md`)
for each scope.

| Stage | Scope                                              |
| ----- | -------------------------------------------------- |
| C-1   | Platform, Core and Workspace                       |
| C-2   | Blueprint, Folio, Atlas, Beacon and Assure         |
| C-3   | Allocate, Vigil and Lens, backend only (UI frozen) |

Keep future-wave rows `Unassessed` on both axes.

## Axis A: benchmark parity

`parity_status` follows the comparison rubric. In short:

| Status            | Evidence needed                                                                                                                     |
| ----------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| Implemented       | Every applicable mandatory assertion passes with implementation and executable evidence.                                            |
| Exceeds-Benchmark | Every mandatory assertion passes and automated comparative evidence proves a stronger outcome without weakening another obligation. |
| Partial           | Conforming implementation or core behavior is evidenced and mandatory assertions remain unimplemented, unverified or blocked.       |
| Missing           | Review establishes the absence of a conforming implementation.                                                                      |
| Divergent         | Evidence demonstrates a contradiction of an applicable mandatory contract. Cite an existing ADR and describe the contradiction.     |
| Cadence-Unique    | A separate production capability has no applicable benchmark counterpart. Record and protect it in the protection ledger.           |
| Unassessed        | Assessment is pending, including when existence has yet to be established.                                                          |

Use atomic positive, negative and boundary assertions, plus race, fault and
replay cases when applicable. `assertions_total` counts Pass, Fail, Unverified
and Blocked; `assertions_passed` counts Pass. Exclude an obligation only with a
recorded, approved applicability rationale. `critical_failure: true` caps the
status at `Partial` or `Divergent`. A blocked or unverified critical assertion
also bars `Implemented` and `Exceeds-Benchmark`.

## Axis B: engineering disposition

`disposition` takes one of these values, which
`tests/architecture/ParityLedgerGovernanceTests.cs` enforces: `Unassessed`,
`Verified-Complete`, `Triaged-OutOfScope`, `Triaged-Defer-PostV1`,
`Triaged-IntentionalDiverge`, `Triaged-Accept`, `Planned-ADR`, `In-Progress`,
`Verified-CI` or `Closed-RTM`. Rows that are `Triaged-OutOfScope`,
`Triaged-Defer-PostV1`, `Triaged-IntentionalDiverge`, `Verified-CI` or
`Closed-RTM` drop out of the scorecard's P0 and P1 candidate list.

The parity status describes the evidence. The disposition records the separate
delivery or closure decision. Link each decision to exact IDs in the
[ADR register](../adr/README.md).

Before Stage D work, review `Missing`, `Partial` and `Divergent` rows through
triage, including intended use and commercial tier. Allocate, Vigil and Lens UI
rows carry `ui_allowed: false` and are `Triaged-Defer-PostV1` when triaged. The
freeze applies to every Tier 3 UI row, including unassessed rows. Tier 3
backend, security, regulated math and GxP API rows remain eligible for P0 and
P1.

## Priority bands

| Priority | Scope                                                                                                                    |
| -------- | ------------------------------------------------------------------------------------------------------------------------ |
| P0       | Part 11, Annex 11, ALCOA+, ASVS L3 blinding and public-edge isolation, flagship journey gates and regulated math oracles |
| P1       | v1.0 executive scorecard differentiators and Tier 1 or Tier 2 pilot parity                                               |
| P2       | Advanced interoperability and standards parity, and Tier 3 backend enhancements                                          |
| P3       | Optional profiles and deferred Tier 3 UI                                                                                 |

## Composite priority score

`priority_score` orders rows within a priority band, highest first:

```text
S = 4 × csa_risk_weight + 3 × tier_weight + 2 × scorecard_weight + dep_weight
```

| Term             | Weights                                                                     |
| ---------------- | --------------------------------------------------------------------------- |
| csa_risk_weight  | `csa_risk` High 3, Medium 2, Low 1                                          |
| tier_weight      | Foundation or Tier 1: 3. Tier 2: 2. Tier 3 backend: 1. Tier 3 UI: 0         |
| scorecard_weight | Direct contribution to the v1.0 executive scorecard 2, supporting 1, none 0 |
| dep_weight       | Depended on by two or more products 2, by one product 1, a leaf 0           |

The maximum score is 27. Record the rationale for the scorecard and dependency
weights in the row's assessment, because the ledger stores only the total. At
equal scores, put a demonstrated critical failure first, then sort by canonical
ID.

## Evidence

- Supply repository-relative `code_evidence` and `test_evidence` paths.
- Record the test case, observed outcome, revision (`last_verified_sha`) and
  any unverified assertions so another reviewer can reproduce the result.
- Record each `Cadence-Unique` and `Exceeds-Benchmark` outcome in
  `docs/parity/protection-ledger.json`, with the preserved invariant and its
  automated regression guard. The rendered view is the
  [protection ledger](protection-ledger.md).
- Cite a valid existing ADR for each divergence and ambiguity disposition that
  claims an existing decision. Link an ADR only when its decision answers the
  outstanding question.

## Editing the ledgers

In a feature PR, edit only the JSON shards for the affected product:
`docs/parity/ledger/<product>.json`, plus `docs/parity/protection-ledger.json`
and `docs/parity/amb-disposition/<product>.json` when they apply. Validate the
rendering with `node scripts/generate-parity-views.mjs --dry-run`. The derived
markdown views, including the [parity scorecard](README.md), are regenerated
after merge by `.github/workflows/repo-sync.yml`. To regenerate or verify them
locally, run `node scripts/generate-parity-views.mjs` or
`node scripts/generate-parity-views.mjs --check`.

Promote requirement tags and production RTM entries once Stage D implementation
and verification are complete.
