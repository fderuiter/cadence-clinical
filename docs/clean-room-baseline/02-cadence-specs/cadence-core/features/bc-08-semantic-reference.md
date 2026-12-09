# Semantic reference

## CORE-FEAT-766 Search terminology concepts

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a release, authorized vocabulary filters, a query and an advertised search mode, Cadence Core shall return ordered concept candidates matching the selected mode and scope.

**Boundary outcome.** When a requested index is unavailable for the pinned release, a classified unavailability outcome identifies the affected mode.

```gherkin
Scenario: Search terminology concepts
  Given a release, authorized vocabulary filters, a query and an advertised search mode
  When a lexical query is narrowed by vocabulary and concept status
  Then the page contains only matching visible concepts and its continuation binds the query and release

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a requested index is unavailable for the pinned release
  Then a classified unavailability outcome identifies the affected mode

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-767 Inspect concept relationships

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a release-bound concept and a supported relation, subset or bounded ancestry request, Cadence Core shall return verified associations within the requested scope.

**Boundary outcome.** When a requested depth exceeds the declared bound, the request receives a limit outcome without uncontrolled traversal.

```gherkin
Scenario: Inspect concept relationships
  Given a release-bound concept and a supported relation, subset or bounded ancestry request
  When a direct relation links two visible concepts
  Then the result identifies the endpoints, relation and direction

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a requested depth exceeds the declared bound
  Then the request receives a limit outcome without uncontrolled traversal

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-768 Resolve retired concepts

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a retired concept identity and the selected release, Cadence Core shall return the recorded disposition and visible successor evidence.

**Boundary outcome.** When the release contains no verified visible successor, the result omits successor details.

```gherkin
Scenario: Resolve retired concepts
  Given a retired concept identity and the selected release
  When the selected release contains a verified replacement
  Then the output retains the original identity and labels the successor separately

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the release contains no verified visible successor
  Then the result omits successor details

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-769 Resolve a data element version

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Registry consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an item identity and optional item version within the selected registry scope, Cadence Core shall return the authorized exact version or the highest available version when the request omits it.

**Boundary outcome.** When the exact requested version is unavailable, an unavailable outcome is returned without substituting another version.

```gherkin
Scenario: Resolve a data element version
  Given an item identity and optional item version within the selected registry scope
  When the consumer requests a retained version older than the highest version
  Then the result cites the requested identity and version with permitted item metadata

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the exact requested version is unavailable
  Then an unavailable outcome is returned without substituting another version

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-770 Disambiguate registry questions

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Registry consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an exact question or permitted concept and classification filters with a registry release scope, Cadence Core shall return the authorized candidate resolution for the supplied criteria.

**Boundary outcome.** When a question matches only an inaccessible item, the response reveals zero candidate identities or counts for that item.

```gherkin
Scenario: Disambiguate registry questions
  Given an exact question or permitted concept and classification filters with a registry release scope
  When one exact question matches two distinct visible item identities
  Then the response indicates ambiguity and exposes only eligible candidates

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When a question matches only an inaccessible item
  Then the response reveals zero candidate identities or counts for that item

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-771 Retrieve permissible value evidence

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Registry consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an element version and a permitted value-domain scope, Cadence Core shall return verified permissible values with their recorded meanings.

**Boundary outcome.** When the selected item version lacks verified value evidence, the response reports unavailable evidence.

```gherkin
Scenario: Retrieve permissible value evidence
  Given an element version and a permitted value-domain scope
  When the same display is used for two values with different meanings
  Then the result preserves both value-to-meaning bindings

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the selected item version lacks verified value evidence
  Then the response reports unavailable evidence

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-772 Resolve cross-reference evidence

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Registry consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a concept or submitted stored value and a pinned, authorized reference context, Cadence Core shall return verified semantic bindings with attribution for each resolved association.

**Boundary outcome.** When an intermediate association is ambiguous or truncated, the unresolved association is reported without asserting a verified end-to-end match.

```gherkin
Scenario: Resolve cross-reference evidence
  Given a concept or submitted stored value and a pinned, authorized reference context
  When a stored synthetic value resolves through its element version to a unique meaning
  Then the result identifies and attributes each verified association

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When an intermediate association is ambiguous or truncated
  Then the unresolved association is reported without asserting a verified end-to-end match

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-773 Identify effective reference releases

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an authorized reference request with an explicit release or a published default, Cadence Core shall return the effective release identity associated with the result.

**Boundary outcome.** When an explicit historical pin is unavailable, the response reports release unavailability without substitution.

```gherkin
Scenario: Identify effective reference releases
  Given an authorized reference request with an explicit release or a published default
  When a current request resolves to a published release
  Then the response identifies that release independently of export date and item version

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When an explicit historical pin is unavailable
  Then the response reports release unavailability without substitution

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```

## CORE-FEAT-774 Attribute reference results

[OBSERVED] Reference contracts and concept or registry resolution assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Terminology consumer supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given a successful reference read through a primary or policy-approved alternate provider, Cadence Core shall identify the authority and producing source of the returned evidence.

**Boundary outcome.** When the alternate cannot establish compatibility or the primary outcome was denial, the response contains zero fallback results.

```gherkin
Scenario: Attribute reference results
  Given a successful reference read through a primary or policy-approved alternate provider
  When an authorized fallback supplies data for the effective pin
  Then the response identifies the alternate source and verified pin

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the alternate cannot establish compatibility or the primary outcome was denial
  Then the response contains zero fallback results

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```
