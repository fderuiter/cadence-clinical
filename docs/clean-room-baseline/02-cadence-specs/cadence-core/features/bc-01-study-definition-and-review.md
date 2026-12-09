# Study definition and review

## CORE-FEAT-701 Register a study

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study author acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a new sponsor-scoped study passes required conformance, Cadence Core shall assign a stable study identity and return its initial revision.

**Boundary outcome.** A repeated submission with an established replay identity returns the original result.

```gherkin
Scenario: Register a study
  Given the study author has current authority in the selected scope
  When a new sponsor-scoped study passes required conformance
  Then Cadence Core will assign a stable study identity and return its initial revision

Scenario: Boundary case for register a study
  Given the study author has authority for the original interaction
  When the caller repeats a submission with its original replay identity
  Then a repeated submission with an established replay identity returns the original result

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-702 Resolve a study revision

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study reviewer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a current or explicit revision selector is authorized, Cadence Core shall return the selected revision and its identity.

**Boundary outcome.** An unknown explicit revision produces a missing result.

```gherkin
Scenario: Resolve a study revision
  Given the study reviewer has current authority in the selected scope
  When a current or explicit revision selector is authorized
  Then Cadence Core will return the selected revision and its identity

Scenario: Boundary case for resolve a study revision
  Given the study reviewer has authority for the original interaction
  When the reviewer requests an unknown explicit revision
  Then an unknown explicit revision produces a missing result

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-703 Amend a study definition

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study author acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When changed content passes conformance against the expected current revision, Cadence Core shall append a new revision under the same study identity.

**Boundary outcome.** A stale expected revision produces a conflict.

```gherkin
Scenario: Amend a study definition
  Given the study author has current authority in the selected scope
  When changed content passes conformance against the expected current revision
  Then Cadence Core will append a new revision under the same study identity

Scenario: Boundary case for amend a study definition
  Given the study author has authority for the original interaction
  When two authors submit different amendments against the same current revision
  Then a stale expected revision produces a conflict

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-704 Replay a study submission

[RECOMMENDED STANDARD] Core shall reconcile retries within the tenant, sponsor, study, delegated client and operation scope after current authority is confirmed.

An equivalent submission has the same scoped replay identity, operation kind, target identity, expected predecessor, pinned profile and canonical semantic payload, including any authored reason and effective instant. Canonicalization uses the pinned field types and fixed ordering of fields, normalizes Unicode and exact decimal values, preserves omission versus explicit null and preserves ordered sequences. A collection may be sorted by stable identity only where the profile explicitly declares it unordered. Do not include server-assigned receipt or recording metadata in comparison. Compare canonical values, using a digest for integrity.

The same scoped key and equivalent values return the original receipt, revision, audit entry and recording time without mutation. Reuse with changed values is a conflict. Changed intent requires a fresh operation identity and an explicit correction or amendment against the current revision under CORE-FEAT-703. Commit under the shared regulated change and evidence contract in PLAT-WF-702.

### Acceptance criteria

```gherkin
Scenario: Replay after a lost reply
  Given an authorized submission committed revision 4 at 09:00 UTC and its receipt was lost
  When the same authorized client repeats the key and equivalent payload at 09:05 UTC
  Then the original revision and 09:00 UTC recording time return with no new write or evidence entry

Scenario: Changed meaning requires an amendment
  Given the original payload leaves the reason detail absent
  When the client reuses its replay identity with an explicit null reason detail
  Then Core reports a conflict and leaves the recorded revision unchanged

Scenario: Concurrent equivalent writes
  Given two deliveries carry the same key and canonical values
  When both reach the commit boundary
  Then one revision and audit entry commit and both authorized callers receive the same result

Scenario: Revoked caller cannot recover a receipt
  Given the client loses its sponsor grant after submission
  When it repeats the original request
  Then no protected receipt, revision or timestamp is disclosed

Scenario: Explicit amendment
  Given an authorized author changes a value after revision 4 is current
  When the author submits a fresh operation identity with expected revision 4 and an amendment reason
  Then Core appends one successor and preserves the prior recording time
```

## CORE-FEAT-705 Migrate a definition

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study steward acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a supported migration is requested with update authority, Cadence Core shall return a new revision in the target model with the same study identity.

**Boundary outcome.** An unsupported migration produces a compatibility error.

```gherkin
Scenario: Migrate a definition
  Given the study steward has current authority in the selected scope
  When a supported migration is requested with update authority
  Then Cadence Core will return a new revision in the target model with the same study identity

Scenario: Boundary case for migrate a definition
  Given the study steward has authority for the original interaction
  When the steward requests a migration absent from the supported profile
  Then an unsupported migration produces a compatibility error

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-706 Withdraw a study

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Records custodian acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When approved withdrawal is requested for an active study, Cadence Core shall exclude the study from ordinary discovery.

**Boundary outcome.** Authorized retained history remains available under its retention policy.

```gherkin
Scenario: Withdraw a study
  Given the records custodian has current authority in the selected scope
  When approved withdrawal is requested for an active study
  Then Cadence Core will exclude the study from ordinary discovery

Scenario: Boundary case for withdraw a study
  Given the records custodian has authority for the original interaction
  When the custodian retrieves evidence after withdrawal
  Then authorized retained history remains available under its retention policy

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-707 Discover study definitions

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study reviewer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a supported filter or title query is submitted, Cadence Core shall return the authorized matching studies in the selected order.

**Boundary outcome.** Continuation preserves the filter and scope and uses a stable tie-breaker.

```gherkin
Scenario: Discover study definitions
  Given the study reviewer has current authority in the selected scope
  When a supported filter or title query is submitted
  Then Cadence Core will return the authorized matching studies in the selected order

Scenario: Boundary case for discover study definitions
  Given the study reviewer has authority for the original interaction
  When the reviewer continues a page containing tied sort values
  Then continuation preserves the filter and scope and uses a stable tie-breaker

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-708 Compare study revisions

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study reviewer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When two revisions and the compared fields are accessible, Cadence Core shall return differences for the requested revision pair.

**Boundary outcome.** An unsupported cross-model comparison produces a compatibility diagnostic.

```gherkin
Scenario: Compare study revisions
  Given the study reviewer has current authority in the selected scope
  When two revisions and the compared fields are accessible
  Then Cadence Core will return differences for the requested revision pair

Scenario: Boundary case for compare study revisions
  Given the study reviewer has authority for the original interaction
  When the reviewer requests comparison of an unsupported model pair
  Then an unsupported cross-model comparison produces a compatibility diagnostic

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-709 Project study content

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study reviewer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a study revision and supported element, design, protocol or timeline selector are supplied, Cadence Core shall return the requested view from that revision.

**Boundary outcome.** Following a reference independently checks access to its target.

```gherkin
Scenario: Project study content
  Given the study reviewer has current authority in the selected scope
  When a study revision and supported element, design, protocol or timeline selector are supplied
  Then Cadence Core will return the requested view from that revision

Scenario: Boundary case for project study content
  Given the study reviewer has authority for the original interaction
  When the reviewer follows a returned reference to a restricted target
  Then following a reference independently checks access to its target

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-710 Preserve schedule relationships

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study designer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a timeline is viewed or exchanged, Cadence Core shall preserve the relationships among its activities, encounters and timing constraints.

**Boundary outcome.** An unresolved relationship is identified as a finding during validation.

```gherkin
Scenario: Preserve schedule relationships
  Given the study designer has current authority in the selected scope
  When a timeline is viewed or exchanged
  Then Cadence Core will preserve the relationships among its activities, encounters and timing constraints

Scenario: Boundary case for preserve schedule relationships
  Given the study designer has authority for the original interaction
  When a schedule candidate references an unknown activity
  Then an unresolved relationship is identified as a finding during validation

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```
