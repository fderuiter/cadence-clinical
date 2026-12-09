# Evidence and delivery bindings

## CORE-FEAT-742 Record attributable change evidence

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Authorized writer acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a governed record change is committed, Cadence Core shall retain evidence binding its version, actor, delegated client if present, event time, recording time and outcome.

**Boundary outcome.** An interrupted operation yields no success acknowledgment without recoverable corresponding evidence.

```gherkin
Scenario: Record attributable change evidence
  Given the authorized writer has current authority in the selected scope
  When a governed record change is committed
  Then Cadence Core will retain evidence binding its version, actor, delegated client if present, event time, recording time and outcome

Scenario: Boundary case for record attributable change evidence
  Given the authorized writer has authority for the original interaction
  When evidence recording is interrupted before the acknowledgment is issued
  Then an interrupted operation yields no success acknowledgment without recoverable corresponding evidence

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-743 Retrieve activity and change evidence

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Auditor acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized evidence request specifies record or activity scope and any time bounds, Cadence Core shall return readable evidence within that scope.

**Boundary outcome.** A retrieval window does not shorten retention.

```gherkin
Scenario: Retrieve activity and change evidence
  Given the auditor has current authority in the selected scope
  When an authorized evidence request specifies record or activity scope and any time bounds
  Then Cadence Core will return readable evidence within that scope

Scenario: Boundary case for retrieve activity and change evidence
  Given the auditor has authority for the original interaction
  When the reviewer narrows the history window and then requests aged evidence with a valid retention grant
  Then a retrieval window does not shorten retention

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-744 Identify the target of clinical provenance

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a lineage record is associated with a defined resource version, Cadence Core shall return lineage targeting that exact version.

**Boundary outcome.** An unresolved target is identified as incomplete lineage.

```gherkin
Scenario: Identify the target of clinical provenance
  Given the clinical client has current authority in the selected scope
  When a lineage record is associated with a defined resource version
  Then Cadence Core will return lineage targeting that exact version

Scenario: Boundary case for identify the target of clinical provenance
  Given the clinical client has authority for the original interaction
  When a lineage record references a version that cannot be resolved
  Then an unresolved target is identified as incomplete lineage

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-745 Expose applicable signature evidence

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Records custodian acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a signed regulated record or authorized export is requested, Cadence Core shall return evidence of signer, signing time and meaning linked to the exact record version.

**Boundary outcome.** An amendment leaves existing signature linkage with the original version.

```gherkin
Scenario: Expose applicable signature evidence
  Given the records custodian has current authority in the selected scope
  When a signed regulated record or authorized export is requested
  Then Cadence Core will return evidence of signer, signing time and meaning linked to the exact record version

Scenario: Boundary case for expose applicable signature evidence
  Given the records custodian has authority for the original interaction
  When a signed version is followed by an amendment
  Then an amendment leaves existing signature linkage with the original version

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-746 Match committed notification events

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Subscription operator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an active authorized subscription matches a committed record change, Cadence Core shall make that specific version eligible for delivery.

**Profile binding.** Under a supported clinical subscription profile, an eligible committed create or update satisfies the active criteria for that resource version. Activation follows CORE-FEAT-783.

**Boundary outcome.** A rejected or rolled-back write has no eligible success event.

```gherkin
Scenario: Match committed notification events
  Given the subscription operator has current authority in the selected scope
  When an active authorized subscription matches a committed record change
  Then Cadence Core will make that specific version eligible for delivery

Scenario: Boundary case for match committed notification events
  Given the subscription operator has authority for the original interaction
  When a matching staged change is rolled back
  Then a rejected or rolled-back write has no eligible success event

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When an active FHIR R4 subscription matches a committed update
  Then the update version becomes eligible once as a logical occurrence

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-747 Dispatch subscribed events

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Delivery operator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an eligible event has an authorized destination and supported channel, Cadence Core shall submit the permitted representation through the selected channel.

**Boundary outcome.** Retryable failure follows the approved budget and exhausted delivery is visible.

```gherkin
Scenario: Dispatch subscribed events
  Given the delivery operator has current authority in the selected scope
  When an eligible event has an authorized destination and supported channel
  Then Cadence Core will submit the permitted representation through the selected channel

Scenario: Boundary case for dispatch subscribed events
  Given the delivery operator has authority for the original interaction
  When the receiver returns retryable failures until the approved retry budget is exhausted
  Then retryable failure follows the approved budget and exhausted delivery is visible

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-748 Resend a retained event version

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Delivery operator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized resend specifies a retained version, Cadence Core shall submit delivery for that exact version within current scope.

**Boundary outcome.** A newer version is not substituted.

```gherkin
Scenario: Resend a retained event version
  Given the delivery operator has current authority in the selected scope
  When an authorized resend specifies a retained version
  Then Cadence Core will submit delivery for that exact version within current scope

Scenario: Boundary case for resend a retained event version
  Given the delivery operator has authority for the original interaction
  When the operator requests a retained version after a newer version was committed
  Then a newer version is not substituted

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-783 Validate subscription activation

[OBSERVED] Subscription and consent decision contracts support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Subscription operator supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an authorized activation request with criteria and a proposed delivery channel, Cadence Core shall activate the request only when its criteria and channel satisfy the effective profile.

**Boundary outcome.** When the requested channel is disabled, the subscription stays inactive with zero deliveries.

```gherkin
Scenario: Validate subscription activation
  Given an authorized activation request with criteria and a proposed delivery channel
  When an eligible request supplies supported criteria and channel
  Then the subscription becomes eligible for committed-change matching

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the requested channel is disabled
  Then the subscription stays inactive with zero deliveries

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-785 Record attributable consent decisions

[OBSERVED] Subscription and consent decision contracts support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Clinical governance reviewer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a disclosure decision covered by the active audit policy, Cadence Core shall record an attributable decision event with the permitted policy context.

**Boundary outcome.** When an unrelated caller attempts to retrieve the decision evidence, the audit interaction reveals zero protected decision details.

```gherkin
Scenario: Record attributable consent decisions
  Given a disclosure decision covered by the active audit policy
  When policy denies disclosure for a synthetic request and requires an audit event
  Then authorized audit retrieval shows the decision and policy context

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When an unrelated caller attempts to retrieve the decision evidence
  Then the audit interaction reveals zero protected decision details

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```
