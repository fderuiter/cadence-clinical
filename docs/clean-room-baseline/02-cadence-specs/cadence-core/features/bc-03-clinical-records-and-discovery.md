# Clinical records and discovery

## CORE-FEAT-720 Create a clinical resource

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized FHIR creation request passes profile validation, Cadence Core shall return the assigned resource identity and initial version.

**Profile binding.** Advertised conditional creates use the published R4 zero, one and multiple eligible match outcomes. Count and mutate within one consistent decision boundary to prevent duplicate logical creates.

**Boundary outcome.** Conditional creation returns the permitted single match or rejects multiple matches.

```gherkin
Scenario: Create a clinical resource
  Given the clinical client has current authority in the selected scope
  When an authorized FHIR creation request passes profile validation
  Then Cadence Core will return the assigned resource identity and initial version

Scenario: Boundary case for create a clinical resource
  Given the clinical client has authority for the original interaction
  When the client repeats conditional creation after one permitted match exists
  Then conditional creation returns the permitted single match or rejects multiple matches

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a supported conditional creation finds multiple eligible matches
  Then the precondition fails and the request commits zero versions

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-721 Read a clinical resource

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When the current or explicit version is requested under policy, Cadence Core shall return the authorized FHIR representation for the selector.

**Boundary outcome.** A deleted current resource and an unknown version have distinguishable outcomes wherever policy permits.

```gherkin
Scenario: Read a clinical resource
  Given the clinical client has current authority in the selected scope
  When the current or explicit version is requested under policy
  Then Cadence Core will return the authorized FHIR representation for the selector

Scenario: Boundary case for read a clinical resource
  Given the clinical client has authority for the original interaction
  When the client reads the current identity after an accepted deletion
  Then a deleted current resource and an unknown version have distinguishable outcomes wherever policy permits

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-722 Update a clinical resource

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a supported replacement or patch passes prior and candidate state authorization and the supplied precondition, Cadence Core shall return the committed version.

**Profile binding.** For advertised conditional updates, use the published R4 match-count behavior, including whether zero matches may create. Compare a supplied If-Match token against the current version at commitment.

**Boundary outcome.** A stale precondition or multiple conditional matches leave state unchanged.

```gherkin
Scenario: Update a clinical resource
  Given the clinical client has current authority in the selected scope
  When a supported replacement or patch passes prior and candidate state authorization and the supplied precondition
  Then Cadence Core will return the committed version

Scenario: Boundary case for update a clinical resource
  Given the clinical client has authority for the original interaction
  When the client submits an update using a superseded version precondition
  Then a stale precondition or multiple conditional matches leave state unchanged

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a second writer changes the current version before the first writer commits
  Then the first writer receives a precondition failure and commits zero versions

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-723 Delete a clinical resource

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a profile permits deletion under current authority, Cadence Core shall return the deletion outcome for the selected resource.

**Boundary outcome.** Ordinary current reads no longer return the active representation.

```gherkin
Scenario: Delete a clinical resource
  Given the clinical client has current authority in the selected scope
  When a profile permits deletion under current authority
  Then Cadence Core will return the deletion outcome for the selected resource

Scenario: Boundary case for delete a clinical resource
  Given the clinical client has authority for the original interaction
  When the clinical client reads the resource after authorized deletion
  Then ordinary current reads no longer return the active representation

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-724 List retained versions

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical reviewer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When authorized history is requested for a study or clinical record, Cadence Core shall return the visible version sequence for that record.

**Profile binding.** For FHIR R4, return authorized history as a history Bundle for the advertised instance, type or system scope.

**Boundary outcome.** A restricted version exposes no content through the sequence.

```gherkin
Scenario: List retained versions
  Given the clinical reviewer has current authority in the selected scope
  When authorized history is requested for a study or clinical record
  Then Cadence Core will return the visible version sequence for that record

Scenario: Boundary case for list retained versions
  Given the clinical reviewer has authority for the original interaction
  When the history includes a version restricted from the reviewer
  Then a restricted version exposes no content through the sequence

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a caller requests history for a supported scope containing hidden versions
  Then the history Bundle excludes the hidden versions and their restricted counts

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-725 Search clinical resources

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When typed predicates, modifiers or supported forward or reverse chains are requested, Cadence Core shall return primary matches evaluated under current policy.

**Profile binding.** Use advertised repeated-value and list combination semantics. Evaluate a composite against one qualifying occurrence. Under strict handling, a rejected predicate produces a structured error with permitted diagnostic fields.

**Boundary outcome.** Unsupported search criteria follow the declared interaction profile.

```gherkin
Scenario: Search clinical resources
  Given the clinical client has current authority in the selected scope
  When typed predicates, modifiers or supported forward or reverse chains are requested
  Then Cadence Core will return primary matches evaluated under current policy

Scenario: Boundary case for search clinical resources
  Given the clinical client has authority for the original interaction
  When the query uses an unsupported search modifier
  Then unsupported search criteria follow the declared interaction profile

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When the two components of a composite match different occurrences on the same resource
  Then that resource is excluded from the primary matches

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-726 Expand clinical search results

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When forward or reverse include is requested in a supported search, Cadence Core shall return authorized related representations separately from primary matches.

**Profile binding.** Identify included resources separately from primary matches. Apply current disclosure policy to both forward and reverse inclusions.

**Boundary outcome.** Restricted related resources are absent.

```gherkin
Scenario: Expand clinical search results
  Given the clinical client has current authority in the selected scope
  When forward or reverse include is requested in a supported search
  Then Cadence Core will return authorized related representations separately from primary matches

Scenario: Boundary case for expand clinical search results
  Given the clinical client has authority for the original interaction
  When an included target is restricted from the caller
  Then restricted related resources are absent

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When an authorized primary record points to a restricted resource
  Then the result omits the included resource without increasing the primary total

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-727 Page clinical search results

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a valid sort or continuation is submitted under current policy, Cadence Core shall return the authorized primary page with any requested supported total.

**Profile binding.** Bind continuation to the effective sort, predicates, result shaping and scope. Re-evaluate consent and authority on each page. CORE-AMB-709 governs concurrent data changes.

**Boundary outcome.** An invalid or mismatched continuation produces a structured error.

```gherkin
Scenario: Page clinical search results
  Given the clinical client has current authority in the selected scope
  When a valid sort or continuation is submitted under current policy
  Then Cadence Core will return the authorized primary page with any requested supported total

Scenario: Boundary case for page clinical search results
  Given the clinical client has authority for the original interaction
  When the client submits a continuation with different search criteria
  Then an invalid or mismatched continuation produces a structured error

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When authority changes after the first page is returned
  Then continuation reveals zero newly restricted entries or counts

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```
