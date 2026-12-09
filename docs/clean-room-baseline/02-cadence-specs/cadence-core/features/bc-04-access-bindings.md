# Access bindings

## CORE-FEAT-728 Authorize an operation

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Human or service principal acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When current operation, tenant, study, site or patient authority is evaluated, Cadence Core shall permit only operations within all applicable grants and restrictions.

**Profile binding.** Apply disclosure checks to primary and related results, totals, diagnostics, bundle entries, deferred status and artifacts. Current consent applies where policy governs disclosure.

**Boundary outcome.** An unknown grant produces denial with zero disclosure.

```gherkin
Scenario: Authorize an operation
  Given the human or service principal has current authority in the selected scope
  When current operation, tenant, study, site or patient authority is evaluated
  Then Cadence Core will permit only operations within all applicable grants and restrictions

Scenario: Boundary case for authorize an operation
  Given the human or service principal has authority for the original interaction
  When the submitted operation has no recognized grant
  Then an unknown grant produces denial with zero disclosure

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a denied caller requests job status through a valid reference
  Then the response exposes zero protected job state, counts or diagnostic content

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-729 Evaluate cross-tenant delegation

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Tenant administrator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a principal requests an explicitly delegated cross-tenant operation, Cadence Core shall limit the operation to the active delegation scope.

**Boundary outcome.** Linkage alone does not grant any additional operation.

```gherkin
Scenario: Evaluate cross-tenant delegation
  Given the tenant administrator has current authority in the selected scope
  When a principal requests an explicitly delegated cross-tenant operation
  Then Cadence Core will limit the operation to the active delegation scope

Scenario: Boundary case for evaluate cross-tenant delegation
  Given the tenant administrator has authority for the original interaction
  When the caller requests an operation absent from the linked-tenant delegation
  Then linkage alone does not grant any additional operation

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-730 Project authorized fields

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized representation includes restricted elements, Cadence Core shall return only permitted elements.

**Boundary outcome.** A nested or referenced resource remains independently subject to policy.

```gherkin
Scenario: Project authorized fields
  Given the clinical client has current authority in the selected scope
  When an authorized representation includes restricted elements
  Then Cadence Core will return only permitted elements

Scenario: Boundary case for project authorized fields
  Given the clinical client has authority for the original interaction
  When the result contains a nested reference to a restricted resource
  Then a nested or referenced resource remains independently subject to policy

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-731 Bind delegated clinical context

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Delegated application acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a valid grant specifies scopes and applicable patient context, Cadence Core shall restrict access to the intersection of the grant, current policy and launch context.

**Boundary outcome.** Revoked refresh authority cannot issue a fresh credential.

```gherkin
Scenario: Bind delegated clinical context
  Given the delegated application has current authority in the selected scope
  When a valid grant specifies scopes and applicable patient context
  Then Cadence Core will restrict access to the intersection of the grant, current policy and launch context

Scenario: Boundary case for bind delegated clinical context
  Given the delegated application has authority for the original interaction
  When the delegated application attempts refresh after revocation
  Then revoked refresh authority cannot issue a fresh credential

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```
