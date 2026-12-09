# Concept set design


These authoring operations apply to observational design metadata within the authorized research scope. Enforce tenant, source and attribute permissions under BLUE-NFR-701. Read-only actions leave saved versions unchanged. Draft changes require write authority and follow the stale-write review in BLUE-AMB-701. Audit attribution follows BLUE-NFR-704 where applicable. Delivery of authoring events remains open under BLUE-AMB-715.

## BLUE-FEAT-776 Search vocabulary

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall present matching coded concepts with their identifiers for a submitted search.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Search vocabulary
  Scenario: Search vocabulary for a permitted researcher
    Given a permitted vocabulary and two synthetic concepts
    When the researcher searches for the label of one concept
    Then the matching concept is selectable by its identifier

  Scenario: Exercise an alternative for search vocabulary
    Given a permitted vocabulary without any concept matching a synthetic label
    When the researcher searches for that label
    Then the result list is empty

  Scenario: Invalid or unavailable input
    Given an authorized researcher selects an unsupported vocabulary release
    When the researcher searches the selected release
    Then the request reports an unsupported release without falling back to a different release

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-777 Select concepts

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall add a selected coded concept to the expression under edit.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Select concepts
  Scenario: Select concepts for a permitted researcher
    Given an editable empty expression and a selected concept
    When the researcher adds that concept
    Then the expression contains a row for the selected identifier

  Scenario: Exercise an alternative for select concepts
    Given an editable expression containing only one concept
    When the researcher removes that concept
    Then the draft is empty

  Scenario: Invalid or unavailable input
    Given a draft and a coded identifier absent from the selected release
    When the researcher attempts to add that identifier
    Then the draft remains unchanged and the identifier is reported as unresolved

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-778 Mark explicit exclusions

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall display the exclusion designation on an expression row when the editor sets it.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Mark explicit exclusions
  Scenario: Mark explicit exclusions for a permitted researcher
    Given an expression containing a parent and a child
    When the researcher marks the child for exclusion
    Then the child remains visible as an exclusion row

  Scenario: Exercise an alternative for mark explicit exclusions
    Given an expression containing a parent and a child
    When the researcher marks the child for exclusion
    Then an unmarked parent remains an inclusion row

  Scenario: Invalid or unavailable input
    Given the requested expression row has been removed
    When the researcher sets its exclusion designation
    Then the request reports a missing row and creates no row

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-779 Configure relationship expansion

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall represent descendant expansion and mapped-concept expansion as independently editable settings.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Configure relationship expansion
  Scenario: Configure relationship expansion for a permitted researcher
    Given an expression row with both expansion settings off
    When the researcher enables mapped-concept expansion only
    Then mapped expansion is selected and descendant expansion stays off

  Scenario: Exercise an alternative for configure relationship expansion
    Given an expression row with both expansion settings off
    When the researcher enables descendant expansion only
    Then descendant expansion is selected and mapped expansion stays off

  Scenario: Invalid or unavailable input
    Given the request supplies an unsupported relationship setting
    When the researcher applies it to a row
    Then the request identifies the unsupported setting and leaves the row unchanged

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-780 Preview resolved membership

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall display the concept membership returned for an expression sent for resolution.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Preview resolved membership
  Scenario: Preview resolved membership for a permitted researcher
    Given an expression containing a parent and a permitted resolution service
    When the researcher requests a membership preview
    Then the returned synthetic child appears in the preview

  Scenario: Exercise an alternative for preview resolved membership
    Given a resolution service configured to return a successful empty result
    When the researcher requests resolution
    Then the membership list is empty
```

[RECOMMENDED STANDARD] Boundary assurance target for the declared research scope. Verify authority independently at the service boundary under ASVS 5.0.0 where the interaction is protected.

```gherkin
Feature: Boundary assurance
  Scenario: Protect failure or denial handling
    Given a resolution request without a returned membership
    When the request fails
    Then the failure is distinguishable from successful empty membership

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-781 Compare concept sets

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall display shared and side-specific membership for selected concept sets using their resolved members.

**Contract boundary** See BLUE-AMB-723 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Compare concept sets
  Scenario: Compare concept sets for a permitted researcher
    Given two selected sets resolved to {A, B} and {B, C}
    When the researcher opens the resolved membership comparison
    Then B is shared, A is left only, and C is right only

  Scenario: Exercise an alternative for compare concept sets
    Given two sets both resolved to {A, B}
    When the researcher opens the resolved comparison
    Then both side-specific partitions are empty

  Scenario: Invalid or unavailable input
    Given membership resolution failed for one of the selected sets
    When the researcher requests comparison
    Then the response identifies comparison as unavailable without treating the failed set as empty

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-782 Exchange set expressions

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall provide a structured export of a selected expression including its row settings.

**Contract boundary** See BLUE-AMB-727 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Exchange set expressions
  Scenario: Exchange set expressions for a permitted researcher
    Given a saved expression with an explicit exclusion and a descendant flag
    When the researcher exports the expression
    Then the exported expression represents both settings

  Scenario: Exercise an alternative for exchange set expressions
    Given a permitted import and a supported expression with an explicit exclusion
    When the researcher imports the expression
    Then the exclusion is available to inspect in the imported draft

  Scenario: Invalid or unavailable input
    Given a saved expression and an incoming expression using an unsupported version
    When the researcher imports the incoming expression
    Then the import reports that version and leaves the saved expression unchanged

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-783 Inspect set versions and metadata

[OBSERVED] Evidence comes from vocabulary and expression controls.

The observational design service shall display the selected saved concept-set version when opening its preview.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Inspect set versions and metadata
  Scenario: Inspect set versions and metadata for a permitted researcher
    Given two saved versions with different expression rows
    When the researcher opens the earlier version
    Then the earlier rows appear in the preview

  Scenario: Exercise an alternative for inspect set versions and metadata
    Given a set version with associated vocabulary release metadata
    When the researcher opens its preview
    Then the authoring version and vocabulary release are separately identified

  Scenario: Invalid or unavailable input
    Given the requested saved expression version is absent
    When the researcher opens that version
    Then the preview reports it as unavailable without substituting the latest version

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```
