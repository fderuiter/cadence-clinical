# Signal evaluation and review

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-714 Derive a comparison score

[RECOMMENDED STANDARD] The statistical monitoring lead shall approve the fixed analysis method, indicator polarity, reference dataset, limits and support policy before results can affect flags or release. Descriptive rates, counts and model residuals remain named evidence. All regulated comparison outputs use a signed standard-deviation scale $z$, not a probability or raw residual scale.

For an eligible group with pinned observed value $x$, reference expectation $\mu$ and reference variance $v$, calculate $z=(x-\mu)/\sqrt v$. For binary rates with pooled rate $p$ and group denominator $n$, use $\mu=p$ and $v=\phi p(1-p)/n$ with approved dispersion $\phi\ge1$. For counts under an approved exposure model, use expected count $\mu=r e$ from pinned reference rate $r$ and exposure $e$, with $v=\phi\mu$. An additional model requires independently qualified expected values and variances on the observed measure. Exact binary probabilities may be displayed as supporting statistics with explicitly named tails and shall have no direct flag threshold.

Missing inputs, nonpositive variance, unsupported model or insufficient support yield an unassessable result and block any dependent automated readiness decision pending approved disposition. Use unrounded values for classification under ASSU-FEAT-715. Display three decimals using ties to even.

### Acceptance criteria

```gherkin
Scenario: Known standardized count
  Given an eligible group has observed count 6, expected count 4 and variance 4
  When the analyst evaluates the indicator
  Then the regulated score is 1.000 and no tail threshold of 2 is met

Scenario: Positive severe boundary
  Given an eligible group has observed count 10, expected count 4 and variance 4
  When the analyst evaluates the indicator under the default severe threshold
  Then the score is 3.000 and the high severe flag applies

Scenario: Negative threshold equality
  Given the observed value is 0, expectation is 4 and variance is 4
  When the analyst evaluates the default watch threshold
  Then the score is -2.000 and the low watch flag applies

Scenario: Zero variance blocks readiness
  Given the observed count is 0 and the pinned model has expected count and variance of 0
  When Assure evaluates the indicator required for release
  Then the result is unassessable and automated readiness is blocked

Scenario: Unsupported profile is refused
  Given a probability-only score has no qualified expectation or variance
  When the analyst tries to use it for a regulated flag
  Then the service reports it as descriptive evidence only and applies no flag
```

## ASSU-FEAT-715 Classify directional risk

[RECOMMENDED STANDARD] The statistical lead approves thresholds $0<L<U$ with defaults $L=2$ and $U=3$. Compute severity on exact $z$ from ASSU-FEAT-714. The classification authority shall return severe if $|z|\ge U$, watch if $L\le |z|<U$, and ordinary if $|z|<L$. The sign supplies high or low direction for watch and severe. Unassessable has no direction or severity.

At each admissible support value, plot funnel watch limits $\mu\pm L\sqrt v$ and severe limits $\mu\pm U\sqrt v$ from the same pinned reference model. The outer limit wins on equality. Display values to three decimals, ties to even. Displayed rounding cannot change classification. Show plot and score as unavailable for missing support or nonpositive variance.

### Acceptance criteria

```gherkin
Scenario: Exact watch limit
  Given expectation is 10 and variance is 4 with default thresholds
  When the observed value is exactly 14
  Then the score is a high watch and the observed value lies on the watch funnel limit

Scenario: Exact severe limit
  Given expectation is 10 and variance is 4 with default thresholds
  When the observed value is exactly 4
  Then the low severe flag applies at the lower severe funnel limit

Scenario: Rounded value does not promote severity
  Given the exact standardized score is 2.9996
  When the result is displayed to three decimals
  Then the screen shows 3.000 while the classification remains high watch

Scenario: Funnel undefined
  Given a group has verified zero variance
  When the analyst asks for limits and severity
  Then no limits or severity are asserted and the group is marked unassessable
```

## ASSU-FEAT-716 Apply minimum accrual

[OBSERVED] Evidence surface is low-enrollment assertions. Statistical programmer and central monitor is the intended actor within the authority constraints above.

The indicator evaluation capability shall suppress score and flag for a retained group below the configured minimum accrual.

**Inputs and validation.** Group result, eligible accrual value and policy minimum. Resolve study and group identity before using the inputs. Use the indicator's stated accrual unit. The synthetic workflow uses exposure units. Preserve the underlying measure when present so sparse evidence remains distinguishable from zero exposure.

**Output and accountability.** Indicator result and assessability. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

Keep the descriptive estimate available when valid. Minimum support may be expressed in participants, accrual or exposure. Suppress classification below minimum. A method policy may also suppress the comparison score. Distinguish positive support with zero events, zero support, missing support and undefined comparison variance. Equality and score visibility depend on the approved method policy.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-716 Apply minimum accrual
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they evaluate an eligible group above the minimum
    Then the result can carry its score and flag

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they evaluate a group with accrual 2 under a minimum of 5
    Then the group remains visible with score and flag unavailable

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Sparse descriptive result
    Given one event and two eligible exposure units against a minimum of five
    When the authorized analyst evaluates the group
    Then the descriptive rate is one half
    And the result has no severity flag
```

## ASSU-FEAT-717 Combine weighted indicator results

[RECOMMENDED STANDARD] The monitoring policy owner fixes the indicator set and nonnegative weights before evaluation. For each group, remove indicators explicitly inactive in the exact policy version and optional indicators whose absence is permitted and reason-coded. A required missing or unassessable indicator blocks the composite. Renormalize across eligible positive weights only.

For group $g$, weights $w_j$ and eligible signed scores $z_{gj}$ from ASSU-FEAT-714, report $C_g=\sum_j w_j z_{gj}/\sum_j w_j$. A denominator of zero is unassessable. This weighted index is not a calibrated standard score. It shall not drive regulated funnel flags or release unless a qualified composite model supplies its own expectation and variance under ASSU-FEAT-714. Return included and excluded weights and reasons, the policy revision and data cutoff. Compare groups for a common ranking only when their contributing sets and weights match. Display three decimal places, ties to even, and use the exact value for approved comparisons.

### Acceptance criteria

```gherkin
Scenario: Known weighted composite
  Given two eligible indicators have weights 3 and 2 and standard scores 2 and 1
  When the review service combines the scores
  Then the index is 1.600 and is identified as a weighted index

Scenario: Inactive indicator is removed
  Given an inactive indicator has weight 3 and the only eligible indicator has weight 2 and score -1
  When the reviewer requests the composite
  Then the remaining denominator is 2 and the index is -1.000

Scenario: Required result absent
  Given one required indicator lacks a qualifying observation
  When Assure prepares the composite for release review
  Then the composite is unassessable and cannot be used as readiness evidence

Scenario: Different contributions cannot rank together
  Given two groups have the same displayed index but different permitted optional omissions
  When the analyst requests a common ranking
  Then the service declines the ranking and lists both contributing sets

Scenario: Zero denominator
  Given every otherwise eligible indicator has weight zero
  When the analyst requests a composite
  Then no numeric value is asserted
```

## ASSU-FEAT-718 Select indicator evidence cohorts

[OBSERVED] Evidence surface is indicator cohort and listing assertions. Statistical programmer and central monitor is the intended actor within the authority constraints above.

The indicator evaluation capability shall select participant evidence according to the named indicator's eligibility criteria.

**Inputs and validation.** Mapped participant context, evidence records and indicator eligibility criteria. Resolve study and group identity before using the inputs. Eligibility is indicator-specific. Preserve distinction between membership, an observed qualifying measure and an unavailable measure. A documented example retains an unrecognized status as missing while keeping the participant in a denominator. General policy is unresolved.

**Output and accountability.** Indicator result and assessability. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-718 Select indicator evidence cohorts
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they supply an eligible participant with qualifying repeated observations
    Then the cohort includes the participant and qualifying evidence

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they supply an eligible participant without a usable measure
    Then the measure is unavailable and cohort membership follows the declared indicator rule

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-719 Consolidate results and metadata

[OBSERVED] Evidence surface is result assembly and metadata assertions. Central monitor and study risk reviewer is the intended actor within the authority constraints above.

The report assembly and review capability shall return consolidated rows attributable to their metric identity.

**Inputs and validation.** Metric result collections with metric, study, group level and snapshot context. Resolve study and group identity before using the inputs. A proposed publication contract reconciles expected result identities before accepting completeness. Equal display labels can identify different groups.

**Output and accountability.** Review evidence or export. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-703 and ASSU-AMB-704.

Reconcile expected results by study, cutoff, revision, group, metric and stratum. Include score, measure, unit, support, estimate and assessability where applicable. A missing metric identity or missing evaluation remains a scoped reconciliation item. Verify publication cannot present the expected set as complete while an item is unresolved.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-719 Consolidate results and metadata
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they combine two named metric collections for the same snapshot
    Then rows retain distinct metric identities and their group context

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they submit a collection without a metric identity
    Then the proposed completeness check records the unidentified collection and withholds complete publication

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Missing expected result identity
    Given an authorized run expecting two uniquely identified metrics
    When one supplied result lacks metric identity
    Then the scoped reconciliation reports the unresolved item
    And the expected result set is not presented as complete
```

## ASSU-FEAT-720 Select comparison snapshots

[OBSERVED] Evidence surface is historical selection assertions. Central monitor and study risk reviewer is the intended actor within the authority constraints above.

The report assembly and review capability shall choose the explicitly selected earlier date or the latest earlier date when selection is absent.

**Inputs and validation.** Current result date and historical result dates with an optional earlier selection. Resolve study and group identity before using the inputs. Selection uses date comparisons in observed history. Same-date revision identity and ties require a separate correction policy.

**Output and accountability.** Review evidence or export. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-703 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-720 Select comparison snapshots
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they offer two earlier dates and explicitly select the older one
    Then the older date is used

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they offer a historical entry on the current date and no earlier entry
    Then no earlier comparator is selected

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-721 Calculate result changes

[OBSERVED] Evidence surface is snapshot change assertions. Central monitor and study risk reviewer is the intended actor within the authority constraints above.

The report assembly and review capability shall return the current value minus its available comparable prior value.

**Inputs and validation.** Current and comparable prior results at the same analytical grain with compatible units. Resolve study and group identity before using the inputs. For comparable results $\Delta=v_{current}-v_{prior}$. Display the original units or percentage points for a rate delta. Differences across a changed cohort or policy need explicit comparability disposition.

**Output and accountability.** Review evidence or export. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-703 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-721 Calculate result changes
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they compare a 30 percent current rate to a 10 percent prior rate
    Then the delta is plus 20 percentage points

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they omit a comparable prior value
    Then the current result remains visible with an unavailable delta

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-722 Render monitoring review views

[OBSERVED] Evidence surface is metric table, history and repeat-measure view assertions. Central monitor and study risk reviewer is the intended actor within the authority constraints above.

The report assembly and review capability shall present selected monitoring results at their assigned review grain.

**Inputs and validation.** Result rows, snapshot history and study or group filters. Resolve study and group identity before using the inputs. Observed review includes tables, charts, historical flags and study/site views. Selected filters are presentation controls. A fallback classification used by a specialized view remains quarantined pending decision.

**Output and accountability.** Review evidence or export. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-703 and ASSU-AMB-704.

Display the latest eligible result and its historical trend within the pinned scope. Preserve severity and comparable bounds in tabular and graphical views with readable labels and unavailable states. An approved supplemental evaluation has its own basis and revision. Verify a missing published flag remains unavailable in each representation.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-722 Render monitoring review views
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they filter a study's results to one authorized site
    Then the view shows that site's results and visible status

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they select a metric whose latest available snapshot is unevaluated
    Then the latest result remains unevaluated in the view

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Trend with unavailable flag
    Given a pinned authorized report with an unavailable current flag and an earlier classified result
    When the monitor views the current summary and trend
    Then both views retain the unavailable current flag and identify the same report revision
```

## ASSU-FEAT-723 Review and export evidence listings

[OBSERVED] Evidence surface is participant listing and export toggle assertions. Central monitor and study risk reviewer is the intended actor within the authority constraints above.

The report assembly and review capability shall offer CSV export for the evidence listing when export is enabled.

**Inputs and validation.** Scoped evidence, listing settings and export enablement. Resolve study and group identity before using the inputs. Participant evidence can include observation and visit details. The listing toggle establishes visible capability. Export authorization, sponsor isolation, blinding and retention require separate controls.

**Output and accountability.** Review evidence or export. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-703 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-723 Review and export evidence listings
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they open an authorized listing with export enabled
    Then the displayed scoped evidence can be exported

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they open the same listing with export disabled
    Then no export action is offered

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```
