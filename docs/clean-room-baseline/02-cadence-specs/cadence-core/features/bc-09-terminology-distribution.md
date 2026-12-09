# Terminology distribution

## CORE-FEAT-775 Discover vocabulary availability

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an authorized release catalog request, Cadence Core shall return current and retained release metadata with controllable vocabulary selection eligibility.

**Boundary outcome.** When a vocabulary is hidden from the consumer, no metadata or facet count reveals it.

```gherkin
Scenario: Discover vocabulary availability
  Given an authorized release catalog request
  When one visible vocabulary requires a grant the consumer lacks
  Then the catalog marks its selection ineligible under policy

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a vocabulary is hidden from the consumer
  Then no metadata or facet count reveals it

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-776 Bind terminology distribution requests

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a supported concept selection or vocabulary package request with current authority and a release selection, Cadence Core shall bind admitted work to the validated release and eligible selection.

**Boundary outcome.** When the endpoint order, availability, entitlement or selection limit fails validation, admission fails with policy-safe feedback and zero work is queued.

```gherkin
Scenario: Bind terminology distribution requests
  Given a supported concept selection or vocabulary package request with current authority and a release selection
  When the consumer selects two available delta endpoints in chronological order
  Then the job records exactly those endpoints

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the endpoint order, availability, entitlement or selection limit fails validation
  Then admission fails with policy-safe feedback and zero work is queued

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-777 Request a vocabulary entitlement

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an authenticated request for a visible vocabulary that permits entitlement requests, Cadence Core shall record the submitted scope for steward review.

**Boundary outcome.** When the requester attempts to submit for an unauthorized scope, no pending request is created.

```gherkin
Scenario: Request a vocabulary entitlement
  Given an authenticated request for a visible vocabulary that permits entitlement requests
  When the requester supplies a vocabulary eligible for review
  Then the request is pending without granting package access

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the requester attempts to submit for an unauthorized scope
  Then no pending request is created

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-778 Apply a vocabulary entitlement decision

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Vocabulary steward supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an explicit authorized grant or revocation for a specified consumer and vocabulary, Cadence Core shall apply the approved scope change under the governing terms.

**Boundary outcome.** When a caller previews the proposed decision, the current entitlement is unchanged.

```gherkin
Scenario: Apply a vocabulary entitlement decision
  Given an explicit authorized grant or revocation for a specified consumer and vocabulary
  When the steward revokes the consumer's grant
  Then subsequent protected selection and retrieval evaluate the revoked grant

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a caller previews the proposed decision
  Then the current entitlement is unchanged

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-779 Report terminology preparation status

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an admitted release-bound request with a current authorized status reader, Cadence Core shall return the recorded state of deferred preparation.

**Boundary outcome.** When preparation fails, the status reports failure without presenting a ready package.

```gherkin
Scenario: Report terminology preparation status
  Given an admitted release-bound request with a current authorized status reader
  When preparation completes for the admitted release
  Then the status reports readiness for that same release

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When preparation fails
  Then the status reports failure without presenting a ready package

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-780 Retrieve a terminology package

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a ready retained package identity and current ownership or permitted delegation and entitlement, Cadence Core shall return the artifact corresponding to the admitted release selection.

**Boundary outcome.** When the grant is revoked after preparation or delegation applies to another package, retrieval returns no artifact or protected history.

```gherkin
Scenario: Retrieve a terminology package
  Given a ready retained package identity and current ownership or permitted delegation and entitlement
  When a permitted delegate requests the package within scope
  Then the response returns the exact authorized artifact

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the grant is revoked after preparation or delegation applies to another package
  Then retrieval returns no artifact or protected history

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-781 Regenerate unavailable terminology artifacts

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an unavailable archive and an explicit authorized rebuild selection, Cadence Core shall bind regeneration to the release designated by that action.

**Boundary outcome.** When the original pin cannot be reconstructed, the outcome identifies unavailability and requires a distinct selection for any current-release request.

```gherkin
Scenario: Regenerate unavailable terminology artifacts
  Given an unavailable archive and an explicit authorized rebuild selection
  When the archived release remains reconstructible and the consumer selects it
  Then the rebuild targets the original pin

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the original pin cannot be reconstructed
  Then the outcome identifies unavailability and requires a distinct selection for any current-release request

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-782 Apply vocabulary release preferences

[OBSERVED] Catalog, entitlement and package lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a published release and a current authorized vocabulary subscription preference, Cadence Core shall determine recipient eligibility from the effective preference and release scope.

**Boundary outcome.** When the subscriber withdraws the preference or loses applicable authority, the subsequent notice is ineligible.

```gherkin
Scenario: Apply vocabulary release preferences
  Given a published release and a current authorized vocabulary subscription preference
  When the subscribed vocabulary receives a new release
  Then the authorized subscriber becomes eligible for notice

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the subscriber withdraws the preference or loses applicable authority
  Then the subsequent notice is ineligible

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```
