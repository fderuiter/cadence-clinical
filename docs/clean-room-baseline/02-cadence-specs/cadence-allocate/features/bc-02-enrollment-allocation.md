# Enrollment and allocation

The actors below require current operation and scope authority. Apply ALLO-FEAT-722 and ALLO-FEAT-724 at protected effects and delivery. Audit material changes and regulated disclosures under ALLO-FEAT-731. Titles identify the acceptance scope.

## ALLO-FEAT-710 Validate enrollment context

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When an authorized submission identifies an enrollment-enabled study and its site, the allocation module shall evaluate the request in the selected tenant, study, site and operating phase.

**Boundary outcome.** The module shall refuse admission with zero new assignments when the site belongs to a different study or enrollment is closed.

```gherkin
Feature: Validate enrollment context
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized submission identifies an enrollment-enabled study and its site
    Then the module will evaluate the request in the selected tenant, study, site and operating phase
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the site belongs to a different study or enrollment is closed
    Then the module will refuse admission with zero new assignments
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to validate enrollment context
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-711 Validate participant pseudonym

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When a submission includes a pseudonym meeting the selected site rule, the allocation module shall accept the pseudonym for admission checks.

**Boundary outcome.** The module shall refuse admission with zero slots consumed and zero raw validation rules disclosed when the value is absent or malformed.

```gherkin
Feature: Validate participant pseudonym
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a submission includes a pseudonym meeting the selected site rule
    Then the module will accept the pseudonym for admission checks
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the value is absent or malformed
    Then the module will refuse admission with zero slots consumed and zero raw validation rules disclosed
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to validate participant pseudonym
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-712 Resolve allocation stratum

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When all required categorical and numeric values each resolve to one permissible level, the allocation module shall select their combined stratum including the site where enabled.

**Boundary outcome.** The module shall refuse admission with zero slots consumed and a scoped validation outcome when a required factor is omitted, unmatched or ambiguous at a boundary.

```gherkin
Feature: Resolve allocation stratum
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When all required categorical and numeric values each resolve to one permissible level
    Then the module will select their combined stratum including the site where enabled
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When a required factor is omitted, unmatched or ambiguous at a boundary
    Then the module will refuse admission with zero slots consumed and a scoped validation outcome
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to resolve allocation stratum
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-713 Enforce capacity

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When a valid submission has headroom at every applicable capacity bound, the allocation module shall admit the request to the allocation decision.

**Boundary outcome.** The module shall refuse admission with zero new assignments when any applicable study, site or partition bound is exhausted.

```gherkin
Feature: Enforce capacity
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a valid submission has headroom at every applicable capacity bound
    Then the module will admit the request to the allocation decision
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When any applicable study, site or partition bound is exhausted
    Then the module will refuse admission with zero new assignments
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to enforce capacity
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-714 Apply effective strategy

[RECOMMENDED STANDARD] The trial statistician approves the immutable design, strategy edition, eligible arms, quotas, covariate registries and random verification commitment before regulated activation. The allocation authority checks ALLO-WF-702 and shall refuse an inactive or unsupported strategy, missing required factors, empty eligible set or exhausted quota. A refusal consumes no random draw or allocation. Correcting old factors cannot change a committed assignment.

For each stratum, serialize decisions by durable admission order. Reserve quota at the same commitment that stores the assignment, evidence and next strategy position. Check global and site limits at commitment when they span strata. A duplicate request returns the prior decision only under the authorized replay contract. An unsuccessful competing request reevaluates current state without consuming a position.

Random input comes from a fixed approved cryptographic generator identified by edition and confidential seed commitment. Bind the sequence to the study, configuration and stratum. Use exact uniform integer draws by discarding out-of-range bits, and fractional probability draws by exact integer sampling from the probability denominator. Evidence identifies seed commitment, stream, draw position and oracle inputs. The independent authorized reviewer can reconstruct after approved access to the seed. Blinded actors receive none of that restricted evidence.

- **Stratified permuted blocks.** Pin a positive integer size and positive integer counts per arm that sum to size and realize the approved ratio. In each stratum, enumerate the block multiset in fixed arm order, then for positions $i=B,\ldots,2$ draw uniform $j\in[1,i]$ and exchange positions $i,j$. Use the next position at a successful commit. If the next arm is ineligible or its quota is exhausted, refuse without skipping it. Only an approved prospective version can change this policy.
- **Minimization.** Pin positive rational target weights $p_a$ summing to 1 and nonnegative rational stratum and factor weights with positive total. For an eligible candidate arm $a$, for each configured margin $m$ (stratum total and the subject's declared factor levels), let $n_{m,b}$ be committed counts and $N_m=\sum_b n_{m,b}$. Compute $D(a)=\sum_m w_m\sum_b |n_{m,b}+\mathbf{1}_{a=b}-p_b(N_m+1)|$ across all design arms. Evaluate eligible arms only. Deterministic mode chooses the first minimum in approved arm order. Biased-coin mode chooses uniformly among minima with approved exact probability $q$ and uniformly among remaining eligible arms with probability $1-q$. When all eligible arms tie, choose uniformly among them. Use no draw in deterministic mode or when only one arm is eligible.
- Other families shall remain disabled for regulated use until the statistician approves a complete independent mathematical oracle with fixed test vectors and the same commitment and evidence controls.

### Acceptance criteria

```gherkin
Scenario: Deterministic minimization tie
  Given A and B each have 0 assignments in the only weighted margin, each has target weight 1/2 and A precedes B
  When the deterministic oracle scores both eligible arms
  Then both scores are 1 and the service assigns A without a random draw

Scenario: Biased coin uses the fixed draw
  Given A is the unique minimum, B is the only alternative, q is 3/4 and the independent uniform draw is integer 3 in [0,3]
  When the oracle evaluates the biased-coin choice
  Then B is selected because only draws 0 through 2 choose the minimum

Scenario: Two requests race for one position
  Given two eligible participants enter the same stratum and the next two independently reproduced block positions are B and A
  When both requests reach commitment before either receives a reply
  Then the first durable admission receives B and the second receives A, with distinct evidence positions

Scenario: Exhausted next arm
  Given the next block position is B and B has no remaining quota
  When an authorized participant is admitted for allocation
  Then the decision is refused and the block position is unchanged

Scenario: Family without an oracle
  Given a design names a family with no approved independent oracle
  When the statistician requests regulated activation
  Then activation is denied and no assignment can use that family

Scenario: Missing authority prevents allocation
  Given an otherwise eligible East participant is submitted by an actor whose East grant was revoked
  When the request reaches the serialized decision boundary
  Then no arm is disclosed and no random position or quota is consumed
```

## ALLO-FEAT-715 Commit assignment

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Allocation service.

When a scoped request passes admission and resolves a permitted arm, the allocation module shall commit one participant-to-arm assignment bound to original inputs and effective design.

**Boundary outcome.** The module shall leave the assignment, occupancy and balancing state unchanged when a precommit check fails.

```gherkin
Feature: Commit assignment
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a scoped request passes admission and resolves a permitted arm
    Then the module will commit one participant-to-arm assignment bound to original inputs and effective design
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When a precommit check fails
    Then the module will leave the assignment, occupancy and balancing state unchanged
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to commit assignment
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-716 Resolve duplicate requests

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When a new enrollment repeats a pseudonym blocked in its configured uniqueness scope, the allocation module shall return a scoped conflict with zero additional assignments.

**Boundary outcome.** The module shall allow admission checks to continue if the new request is otherwise eligible when the same value belongs to another site under site-local uniqueness.

```gherkin
Feature: Resolve duplicate requests
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a new enrollment repeats a pseudonym blocked in its configured uniqueness scope
    Then the module will return a scoped conflict with zero additional assignments
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the same value belongs to another site under site-local uniqueness
    Then the module will allow admission checks to continue if the new request is otherwise eligible
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to resolve duplicate requests
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-717 Preserve concurrent admission limits

[INFERRED: High] Concurrent admission assertions support the invariant. Verify across the deployed topology.

**Actor.** Allocation service.

When two distinct eligible submissions compete for the last applicable slot, the allocation module shall commit at most one assignment.

**Boundary outcome.** The module shall commit at most one assignment for that key when simultaneous submissions share a uniqueness key.

```gherkin
Feature: Preserve concurrent admission limits
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When two distinct eligible submissions compete for the last applicable slot
    Then the module will commit at most one assignment
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When simultaneous submissions share a uniqueness key
    Then the module will commit at most one assignment for that key
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to preserve concurrent admission limits
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-718 Correct or release participant records

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study or site operator.

When an authorized operator submits a reasoned valid replacement pseudonym in an eligible study state, the allocation module shall preserve the arm and record the pseudonym correction.

**Boundary outcome.** The module shall retain occupancy for withdrawal and return capacity at most once on release when an authorized operator records withdrawal or release and repeats the action.

```gherkin
Feature: Correct or release participant records
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized operator submits a reasoned valid replacement pseudonym in an eligible study state
    Then the module will preserve the arm and record the pseudonym correction
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an authorized operator records withdrawal or release and repeats the action
    Then the module will retain occupancy for withdrawal and return capacity at most once on release
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to correct or release participant records
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-719 Preserve decision covariates

[RECOMMENDED STANDARD] ICH E6(R3) intended-use assurance, traceability or participant protection supplies the control. See the open policy decisions in the ambiguity register.

**Actor.** Study or site operator.

When an authorized late covariate correction is accepted under study policy, the allocation module shall retain the original allocation inputs in decision history.

**Boundary outcome.** The module shall preserve the original arm and exclude the corrected value from future decision inputs until approved when a correction arrives after the decision and the future-use policy is unresolved.

```gherkin
Feature: Preserve decision covariates
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized late covariate correction is accepted under study policy
    Then the module will retain the original allocation inputs in decision history
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When a correction arrives after the decision and the future-use policy is unresolved
    Then the module will preserve the original arm and exclude the corrected value from future decision inputs until approved
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to preserve decision covariates
    Then the module denies the request with zero unauthorized changes or disclosures
```
