# Conformance and terminology

## CORE-FEAT-711 Advertise supported profiles

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Exchange client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When effective capabilities are requested for the active context, Cadence Core shall return the supported interface, model and interaction combinations.

**Profile binding.** For an enabled FHIR R4 endpoint, the effective capability response is a CapabilityStatement with the active release, formats, resource types and authorized interactions.

**Boundary outcome.** A disabled interaction is absent from the supported set.

```gherkin
Scenario: Advertise supported profiles
  Given the exchange client has current authority in the selected scope
  When effective capabilities are requested for the active context
  Then Cadence Core will return the supported interface, model and interaction combinations

Scenario: Boundary case for advertise supported profiles
  Given the exchange client has authority for the original interaction
  When a client discovers capabilities in a tenant with transactions disabled
  Then a disabled interaction is absent from the supported set

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a client requests the FHIR R4 capability for a tenant with transactions disabled
  Then the CapabilityStatement includes its active release and omits the transaction interaction

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-712 Run standalone study validation

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study author acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a candidate declares a supported model release, Cadence Core shall return findings for structure, reference integrity and schedule rules.

**Boundary outcome.** Validation leaves study state unchanged.

```gherkin
Scenario: Run standalone study validation
  Given the study author has current authority in the selected scope
  When a candidate declares a supported model release
  Then Cadence Core will return findings for structure, reference integrity and schedule rules

Scenario: Boundary case for run standalone study validation
  Given the study author has authority for the original interaction
  When the validator finishes evaluating a valid candidate
  Then validation leaves study state unchanged

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-713 Gate study writes on conformance

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Study author acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When mandatory validation of a proposed write completes, Cadence Core shall permit commitment only on an acceptable result for the exact candidate and effective context.

**Boundary outcome.** Unavailable validation returns an indeterminate result and creates no revision.

```gherkin
Scenario: Gate study writes on conformance
  Given the study author has current authority in the selected scope
  When mandatory validation of a proposed write completes
  Then Cadence Core will permit commitment only on an acceptable result for the exact candidate and effective context

Scenario: Boundary case for gate study writes on conformance
  Given the study author has authority for the original interaction
  When the mandatory validator times out before returning a result
  Then unavailable validation returns an indeterminate result and creates no revision

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-714 Bind conformance evidence to context

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Conformance operator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a result is reused for the exact candidate, model, rule and vocabulary releases, Cadence Core shall return the result bound to that context.

**Profile binding.** For clinical assessments, the context also binds the implementation guide and its transitive terminology dependencies. Outbound terminology requests follow the permitted field projection.

**Boundary outcome.** Changing the context prevents reuse.

```gherkin
Scenario: Bind conformance evidence to context
  Given the conformance operator has current authority in the selected scope
  When a result is reused for the exact candidate, model, rule and vocabulary releases
  Then Cadence Core will return the result bound to that context

Scenario: Boundary case for bind conformance evidence to context
  Given the conformance operator has authority for the original interaction
  When the effective rule release changes between validation requests
  Then changing the context prevents reuse

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When an implementation guide changes while the candidate and base model release remain the same
  Then the assessment for the old guide cannot authorize the proposed write

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-715 Expand a value set

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a supported versioned ValueSet and valid filter and page controls are supplied, Cadence Core shall return the requested page of matching concepts.

**Profile binding.** Expansion members use the effective ValueSet version and pinned code systems. A filter or page change cannot silently change either pin.

**Boundary outcome.** An unresolved release yields a structured failure.

```gherkin
Scenario: Expand a value set
  Given the clinical client has current authority in the selected scope
  When a supported versioned ValueSet and valid filter and page controls are supplied
  Then Cadence Core will return the requested page of matching concepts

Scenario: Boundary case for expand a value set
  Given the clinical client has authority for the original interaction
  When a client requests an unavailable ValueSet release
  Then an unresolved release yields a structured failure

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When the continuation requests a different terminology release
  Then the response rejects the incompatible continuation without returning expansion members

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-716 Validate a coding

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a coding is submitted against a supported ValueSet release, Cadence Core shall return its membership outcome with any applicable authoritative display finding.

**Boundary outcome.** An unavailable definition yields an indeterminate outcome.

```gherkin
Scenario: Validate a coding
  Given the clinical client has current authority in the selected scope
  When a coding is submitted against a supported ValueSet release
  Then Cadence Core will return its membership outcome with any applicable authoritative display finding

Scenario: Boundary case for validate a coding
  Given the clinical client has authority for the original interaction
  When the required definition cannot be resolved
  Then an unavailable definition yields an indeterminate outcome

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-717 Look up a code

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a code and supported system version are provided, Cadence Core shall return the code details for that version.

**Profile binding.** An offered batch lookup associates each authorized result with its requested system, release and identifier. Each item uses the same exact-match rule as individual lookup.

**Boundary outcome.** The same code in another version does not substitute for the requested entry.

```gherkin
Scenario: Look up a code
  Given the clinical client has current authority in the selected scope
  When a code and supported system version are provided
  Then Cadence Core will return the code details for that version

Scenario: Boundary case for look up a code
  Given the clinical client has authority for the original interaction
  When only a different version of the code is available
  Then the same code in another version does not substitute for the requested entry

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a batch contains one exact match and one identifier present only in another release
  Then the response returns the exact match and a separate unavailable outcome for the unmatched identifier

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-718 Translate a coding

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a source coding and supported ConceptMap are supplied, Cadence Core shall return applicable target codings with their mapping relationships.

**Boundary outcome.** An unmatched coding yields an explicit no-match result.

```gherkin
Scenario: Translate a coding
  Given the clinical client has current authority in the selected scope
  When a source coding and supported ConceptMap are supplied
  Then Cadence Core will return applicable target codings with their mapping relationships

Scenario: Boundary case for translate a coding
  Given the clinical client has authority for the original interaction
  When the selected map contains no target for the source coding
  Then an unmatched coding yields an explicit no-match result

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-719 Import terminology

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Terminology administrator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized tenant submits a supported terminology package, Cadence Core shall make the accepted release available within its authorized scope.

**Boundary outcome.** Invalid definitions leave the selected release unchanged.

```gherkin
Scenario: Import terminology
  Given the terminology administrator has current authority in the selected scope
  When an authorized tenant submits a supported terminology package
  Then Cadence Core will make the accepted release available within its authorized scope

Scenario: Boundary case for import terminology
  Given the terminology administrator has authority for the original interaction
  When the package contains an invalid definition
  Then invalid definitions leave the selected release unchanged

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-759 Assess clinical representation conformance

[OBSERVED] Clinical exchange profiles and validation assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Conformance reviewer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a clinical candidate and an authorized, pinned FHIR release and profile context, Cadence Core shall return structured findings for base structure and applicable profile constraints.

**Boundary outcome.** When a profile package is incompatible with the selected model release, the context is rejected before assessment.

```gherkin
Scenario: Assess clinical representation conformance
  Given a clinical candidate and an authorized, pinned FHIR release and profile context
  When a candidate violates profile cardinality
  Then the finding identifies the permitted expression, issue code and severity

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a profile package is incompatible with the selected model release
  Then the context is rejected before assessment

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-760 Select effective clinical profiles

[OBSERVED] Clinical exchange profiles and validation assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Conformance reviewer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a candidate with profile declarations and a published selection policy, Cadence Core shall determine the applicable profiles under the declared, explicitly selected and implied profile rules.

**Boundary outcome.** When a required declaration is absent or a prohibited declaration is present, the policy returns a blocking finding.

```gherkin
Scenario: Select effective clinical profiles
  Given a candidate with profile declarations and a published selection policy
  When an authorized candidate omits its declaration and policy supplies an implied profile
  Then the implied profile is applied

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a required declaration is absent or a prohibited declaration is present
  Then the policy returns a blocking finding

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-761 Gate clinical writes on conformance

[RECOMMENDED STANDARD] The pinned interoperability and integrity baseline support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Clinical client supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a proposed clinical mutation and the effective blocking policy for its exact candidate and context, Cadence Core shall reject a mutation when its assessment meets the blocking condition.

**Boundary outcome.** When a required assessment is unavailable or a blocking finding is present, no version or success event is produced.

```gherkin
Scenario: Gate clinical writes on conformance
  Given a proposed clinical mutation and the effective blocking policy for its exact candidate and context
  When a valid candidate satisfies the active policy
  Then the mutation is eligible for other admission checks

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a required assessment is unavailable or a blocking finding is present
  Then no version or success event is produced

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-762 Compare matching clinical assessments

[RECOMMENDED STANDARD] The pinned interoperability and integrity baseline support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Conformance reviewer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given standalone and write-path findings for the same candidate, releases, dependency pins and normalization policy, Cadence Core shall classify matching and divergent findings by permitted severity, code and expression.

**Boundary outcome.** When the terminology pins differ, the comparison reports unmatched contexts without claiming equivalence.

```gherkin
Scenario: Compare matching clinical assessments
  Given standalone and write-path findings for the same candidate, releases, dependency pins and normalization policy
  When matching findings differ only in presentation order
  Then the comparison reports equivalent findings

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the terminology pins differ
  Then the comparison reports unmatched contexts without claiming equivalence

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-763 Qualify clinical release conversion

[OBSERVED] Clinical exchange profiles and validation assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Exchange client supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a candidate and a declared source and target FHIR release pair, Cadence Core shall return the target representation for the supported mapping.

**Boundary outcome.** When an undeclared pair is requested, conversion is rejected.

```gherkin
Scenario: Qualify clinical release conversion
  Given a candidate and a declared source and target FHIR release pair
  When a supported mapping preserves the candidate value, unit and reference
  Then target validation confirms all three

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When an undeclared pair is requested
  Then conversion is rejected

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-764 Disclose clinical conversion loss

[RECOMMENDED STANDARD] The pinned interoperability and integrity baseline support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Exchange client supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an assessed conversion with identifiable semantic losses, Cadence Core shall report each clinically meaningful value, unit or relationship that the mapping cannot preserve.

**Boundary outcome.** When the caller offers an incompatible release to an ordinary mutation, the request is rejected without silently converting it.

```gherkin
Scenario: Disclose clinical conversion loss
  Given an assessed conversion with identifiable semantic losses
  When a synthetic relationship has no target mapping
  Then the report identifies the affected relationship and governed use follows the approved loss policy

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the caller offers an incompatible release to an ordinary mutation
  Then the request is rejected without silently converting it

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-765 Assess terminology bindings

[OBSERVED] Clinical exchange profiles and validation assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Conformance reviewer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a coding and an effective profile with a pinned code system, value set and binding strength, Cadence Core shall classify the terminology finding under the selected binding policy.

**Boundary outcome.** When a required dependency is unavailable, membership is reported as indeterminate under CORE-FEAT-716.

```gherkin
Scenario: Assess terminology bindings
  Given a coding and an effective profile with a pinned code system, value set and binding strength
  When the same code is outside two sets with different binding policies
  Then the findings reflect the respective binding strengths

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a required dependency is unavailable
  Then membership is reported as indeterminate under CORE-FEAT-716

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```
