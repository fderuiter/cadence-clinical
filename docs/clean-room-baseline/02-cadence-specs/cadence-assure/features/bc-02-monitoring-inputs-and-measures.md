# Monitoring inputs and measures

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-705 Recognize input domains

[OBSERVED] Evidence surface is mapping intake assertions. Data steward is the intended actor within the authority constraints above.

The data preparation capability shall reject intake when a declared input domain is absent.

**Inputs and validation.** Extract inventory and declared domain identities. Resolve study and group identity before using the inputs. Distinguish a missing domain from a present domain containing zero rows. Required-field omission across mapping paths remains open under ASSU-AMB-707.

**Output and accountability.** Mapped domain or input exception. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-707 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-705 Recognize input domains
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they provide the declared event and cohort domains
    Then intake recognizes both domains

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they omit the event domain
    Then intake returns a domain-level error and no accepted batch

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-706 Project and convert fields

[OBSERVED] Evidence surface is mapping schema and conversion assertions. Data steward is the intended actor within the authority constraints above.

The data preparation capability shall return available declared fields under their target names and declared types.

**Inputs and validation.** Recognized domain and source-to-target field declarations with types. Resolve study and group identity before using the inputs. Carry target type and unit across the calculation handoff. A conversion error or invalid value needs a separate stewardship disposition. An SDTM-like shape supplies no versioned exchange guarantee.

**Output and accountability.** Mapped domain or input exception. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-707 and ASSU-AMB-704.

For event and exposure batches, resolve the declared input domains and the required contribution fields before projection. A missing required domain blocks publication and returns a domain-level diagnostic. Preserve the distinction between a supplied empty domain and an absent domain.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-706 Project and convert fields
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they map the text value "12" to an integer field
    Then the target contains integer 12

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they omit a declared optional source field
    Then the available fields are mapped and the optional field is absent

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Required input is absent
    Given an authorized study batch with a required declared event domain
    When the steward submits the batch without that domain
    Then the scoped diagnostic identifies the absent domain
    And no new result revision is published
```

## ASSU-FEAT-707 Compose mapping declarations

[OBSERVED] Evidence surface is declaration merge assertions. Data steward is the intended actor within the authority constraints above.

The data preparation capability shall collapse identical overlapping field declarations to a single declaration.

**Inputs and validation.** Domain declarations identified by target field. Resolve study and group identity before using the inputs. Exact duplicates are collapsible within a domain and target identity. The conflict scenario is a proposed integrity control. Observed precedence is quarantined in file 06.

**Output and accountability.** Mapped domain or input exception. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-707 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-707 Compose mapping declarations
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they compose two identical numeric field declarations
    Then one numeric declaration remains

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they submit incompatible declarations for the same field
    Then the conflict is surfaced for stewardship review without an implicitly accepted policy

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-708 Link participants and groups

[OBSERVED] Evidence surface is mapping enrichment and cohort preparation assertions. Data steward is the intended actor within the authority constraints above.

The data preparation capability shall carry the cohort group assignment into matched analysis contributions.

**Inputs and validation.** Study-scoped participant keys, group membership and repeated observations. Resolve study and group identity before using the inputs. Repeated observations can survive enrichment without a match. Rate preparation excludes rows lacking an assigned group. Cross-study collisions and reassignment across the cutoff require independent verification.

**Output and accountability.** Mapped domain or input exception. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-707 and ASSU-AMB-704.

Use scoped participant identity to associate qualifying events and exposure with the contributing group within the pinned analysis window. A missing or conflicting assignment leaves the contribution unresolved and visible in the scoped reconciliation. Verify that identical participant labels at different studies remain separate.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-708 Link participants and groups
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they supply matching participant keys with one assigned site
    Then the contribution uses the cohort site identity

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they supply a contribution without a cohort group
    Then the rate input excludes the ungrouped contribution

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Scoped group association
    Given two studies use the same local participant label
    When an authorized analyst evaluates events and exposure in the first study
    Then only contributions from the first study determine its group result
```

## ASSU-FEAT-709 Execute configured metrics

[OBSERVED] Evidence surface is callable execution and configuration examples. Statistical programmer is the intended actor within the authority constraints above.

The metric calculation capability shall return results produced by the selected active metric definitions.

**Inputs and validation.** Mapped datasets, active metric definitions, declared method and grouping. Resolve study and group identity before using the inputs. Metric identity and method version belong to the proposed run record. No evidence establishes a hosted execution service, scheduling or transactional publication.

**Output and accountability.** Measure or calculation diagnostic. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-709 Execute configured metrics
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they select one supported active metric over site groups
    Then the result is identified with that metric and group level

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they request an unsupported method
    Then execution reports a configuration error and yields no result for the method

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-710 Prepare count and sum contributions

[OBSERVED] Evidence surface is rate input assertions. Statistical programmer is the intended actor within the authority constraints above.

The metric calculation capability shall prepare participant contributions according to each side's selected count or sum mode.

**Inputs and validation.** Cohort and contribution rows with participant keys, aggregation mode and numeric unit for each sum. Resolve study and group identity before using the inputs. Count qualifying rows or sum the named numeric values independently on each side. A participant without a matching contribution may receive zero under the observed cohort-anchored calculation. An absent measure needed for sum is a distinct input condition.

**Output and accountability.** Measure or calculation diagnostic. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-710 Prepare count and sum contributions
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they supply two event rows of magnitudes 2 and 3 for one participant
    Then count mode yields 2 and sum mode yields 5

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they select sum without the required numeric measure
    Then input validation fails before any rate is produced

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-711 Calculate grouped rates

[OBSERVED] Evidence surface is grouped rate assertions. Statistical programmer is the intended actor within the authority constraints above.

The metric calculation capability shall return the ratio of total numerator to total denominator for each group with positive exposure.

**Inputs and validation.** Participant numerators and denominators, group identity, analysis level and compatible units. Resolve study and group identity before using the inputs. For group $g$, $R_g=\frac{\sum_{i\in g}n_i}{\sum_{i\in g}d_i}$ when $\sum d_i>0$. Report the numerator and denominator at the same level and stratum. Zero events with exposure yield zero. Zero exposure yields an undefined rate.

**Output and accountability.** Measure or calculation diagnostic. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

For positive eligible exposure, the descriptive rate is $r_g = k N_g/D_g$, where $k$ is the display scaling factor, $N_g$ the qualifying count or sum and $D_g$ the eligible exposure in the declared unit. A positive denominator with zero events yields zero. Zero or missing denominator yields an unavailable rate with a reason. Verify 3 events over 60 days with $k=100$ gives 5 per 100 days.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-711 Calculate grouped rates
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they give participants at one site contributions 1 of 2 and 2 of 8
    Then the site rate is 3 of 10

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they include a group with zero total exposure
    Then the group contributes no defined rate

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed

  Scenario: Scaled exposure rate
    Given an authorized cohort with three qualifying events in 60 eligible days
    When the analyst reports the rate per 100 eligible days
    Then the result is five events per 100 eligible days
```

## ASSU-FEAT-712 Evaluate statistical measures

[OBSERVED] Evidence surface is statistical method and boundary assertions. Statistical programmer is the intended actor within the authority constraints above.

The metric calculation capability shall return the method-specific group evaluation for valid inputs.

**Inputs and validation.** Group measures, required exposure and group size, selected method and reference population. Resolve study and group identity before using the inputs. Select reference population, method and units explicitly. Predictive bounds are method-dependent. Missing required fields or unusable values must be distinguishable from an evaluated neutral result. Model choice and rounding require methods review.

**Output and accountability.** Measure or calculation diagnostic. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-712 Evaluate statistical measures
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they supply valid count and exposure inputs for a supported evaluation
    Then the output retains the group and provides its method-specific score

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they omit a required exposure field
    Then the evaluation returns an input error without publishing a score

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```

## ASSU-FEAT-713 Assemble distribution evidence

[OBSERVED] Evidence surface is optional distribution consolidation assertions. Statistical programmer is the intended actor within the authority constraints above.

The metric calculation capability shall consolidate only distributions supplied by the evaluated metrics.

**Inputs and validation.** Available metric distributions and their group level, study and snapshot. Resolve study and group identity before using the inputs. Distribution evidence is optional and does not imply a reconstructable source dataset. Preserve strata and measure units where supplied.

**Output and accountability.** Measure or calculation diagnostic. For the proposed handoff, a completed or rejected operation is attributable to an actor, input revision and policy revision in ASSU-WF-701. A concurrent correction receives a distinct revision. Equivalent requests against pinned revisions are compared by semantic output. Actual event delivery and replay remain unverified. See ASSU-AMB-702 and ASSU-AMB-704.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-713 Assemble distribution evidence
  Scenario: Accepted input
    Given the actor is authorized for the study and operation
    When they supply site and country distributions for one study and date
    Then both levels retain their study and date

  Scenario: Boundary or exception
    Given the actor is authorized for the study and operation
    When they submit a result set without distribution output
    Then the distribution collection is empty

  Scenario: Proposed denial control
    Given a caller lacks access to the study or requested evidence
    When the caller requests this operation
    Then the request is denied
    And no protected values, counts or export artifacts are disclosed
```
