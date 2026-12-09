# bc-05 USDM and FHIR core spine

## PLAT-FEAT-705 USDM and FHIR core spine

[INFERRED: High] Named-version read, structured design exchange, profile validation and conversion-loss diagnostics have supporting behavior. Governing a common identity and version model is [RECOMMENDED STANDARD]. Profiles and join ownership are open under PLAT-AMB-705.

The design authority owns published study definitions. The clinical custodian owns clinical identities and resource versions. The platform registry designates one authority per entity type and namespace. Mappings distinguish a study definition from operational study records and a participant enrollment from a clinical person.

### Requirements

1. The spine shall identify each object by authority, type and stable logical identifier within its declared scope.
2. The spine shall resolve an explicit historical reference to the named retained version.
3. The write boundary shall reject an update whose required version precondition is stale.
4. The exchange owner shall declare the USDM release or FHIR R4 profiles, terminology versions, supported interactions, mappings and rejection granularity before enabling exchange.
5. The exchange boundary shall validate input against the declared profile before committing affected data.
6. The exchange boundary shall reject unsupported releases with a structured diagnostic scoped to the caller's authority.
7. The exchange boundary shall report each declared lossy mapping before accepting a conversion subject to the approved policy.
8. The exchange boundary shall preserve required values, relationships and units across each supported lossless round trip.

### Acceptance criteria

```gherkin
Feature: USDM and FHIR core spine

Scenario: Round trip a pinned study version
  Given an authorized client and a valid payload for a declared profile
  When the named version is exchanged and read back
  Then its identity, version, required relationships, values and units are preserved

Scenario: Invalid or unsupported exchange
  Given a request with an unsupported release or missing mandatory data
  When the client submits it
  Then the response identifies the permitted diagnostic and the rejected unit has no committed changes

Scenario: Unauthorized or stale update
  Given a cross-scope request or a stale required version
  When the client submits an update
  Then no affected entity changes
```
