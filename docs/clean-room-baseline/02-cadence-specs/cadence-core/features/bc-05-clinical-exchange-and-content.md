# Clinical exchange and content

## CORE-FEAT-732 Process independent bundle entries

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical integration acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a supported FHIR batch contains valid and invalid entries, Cadence Core shall return an independent outcome for each processed entry.

**Profile binding.** Dispatch using the supported envelope type. Preserve response entry correlation in request order. Evaluate each entry under its own applicable policy and preconditions.

**Boundary outcome.** A failed entry leaves earlier successful entries committed.

```gherkin
Scenario: Process independent bundle entries
  Given the clinical integration has current authority in the selected scope
  When a supported FHIR batch contains valid and invalid entries
  Then Cadence Core will return an independent outcome for each processed entry

Scenario: Boundary case for process independent bundle entries
  Given the clinical integration has authority for the original interaction
  When a later batch entry fails after an earlier entry commits
  Then a failed entry leaves earlier successful entries committed

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When a first entry is denied and a second entry is permitted
  Then the first response reports denial and the second reports its independent outcome in request order

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-733 Commit a transaction bundle

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical integration acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a transaction is enabled and all entries, version checks and reference bindings pass, Cadence Core shall commit the bundle as a unit.

**Profile binding.** Use the supported transaction envelope, resolve temporary references within the work unit and correlate successful response entries by original order. Each entry has independent authority and validation guards before atomic commitment.

**Boundary outcome.** A failure leaves zero committed entries and zero successful-change events.

```gherkin
Scenario: Commit a transaction bundle
  Given the clinical integration has current authority in the selected scope
  When a transaction is enabled and all entries, version checks and reference bindings pass
  Then Cadence Core will commit the bundle as a unit

Scenario: Boundary case for commit a transaction bundle
  Given the clinical integration has authority for the original interaction
  When a stale entry precondition rejects a transaction containing a matching subscription change
  Then a failure leaves zero committed entries and zero successful-change events

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When one entry fails authorization after the transaction resolves a temporary reference
  Then zero resource or history entries and zero success events survive

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-734 Report deferred batch outcomes

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical integration acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an accepted deferred batch is polled, Cadence Core shall return its authorized state and available per-entry results.

**Boundary outcome.** Cancellation reports completed effects separately from work left unprocessed.

```gherkin
Scenario: Report deferred batch outcomes
  Given the clinical integration has current authority in the selected scope
  When an accepted deferred batch is polled
  Then Cadence Core will return its authorized state and available per-entry results

Scenario: Boundary case for report deferred batch outcomes
  Given the clinical integration has authority for the original interaction
  When the client cancels after one independent entry has committed
  Then cancellation reports completed effects separately from work left unprocessed

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-735 Select an export population

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Export client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized tenant, patient or group export is accepted with supported filters, Cadence Core shall select records within its permitted scope and declared cutoff.

**Boundary outcome.** An incremental deletion result is available only where the profile and authority permit it.

```gherkin
Scenario: Select an export population
  Given the export client has current authority in the selected scope
  When an authorized tenant, patient or group export is accepted with supported filters
  Then Cadence Core will select records within its permitted scope and declared cutoff

Scenario: Boundary case for select an export population
  Given the export client has authority for the original interaction
  When the client requests incremental deletion data without the required privilege
  Then an incremental deletion result is available only where the profile and authority permit it

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-736 Publish export results

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Export client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an asynchronous export completes, Cadence Core shall return an authorized manifest of typed NDJSON results.

**Profile binding.** Current authority applies to each file and the status view, including delegated retrieval. Before following a manifest reference, consumers can reconcile its type and result with the authorized job.

**Boundary outcome.** Revocation prevents status and artifact retrieval under the withdrawn grant.

```gherkin
Scenario: Publish export results
  Given the export client has current authority in the selected scope
  When an asynchronous export completes
  Then Cadence Core will return an authorized manifest of typed NDJSON results

Scenario: Boundary case for publish export results
  Given the export client has authority for the original interaction
  When an administrator revokes access before the client polls and fetches the artifact
  Then revocation prevents status and artifact retrieval under the withdrawn grant

Scenario: Verify the effective profile
  Given the operation offered under the applicable profile
  When an artifact request arrives after the caller loses the applicable grant
  Then the request exposes zero output bytes or protected artifact metadata

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-737 Cancel an export

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Export client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized cancellation targets an unfinished export, Cadence Core shall return the resulting job disposition.

**Boundary outcome.** A race with completion returns the actual terminal state.

```gherkin
Scenario: Cancel an export
  Given the export client has current authority in the selected scope
  When an authorized cancellation targets an unfinished export
  Then Cadence Core will return the resulting job disposition

Scenario: Boundary case for cancel an export
  Given the export client has authority for the original interaction
  When cancellation races with completion
  Then a race with completion returns the actual terminal state

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-738 Store versioned binary content

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When an authorized creation or replacement supplies accepted media, Cadence Core shall return the content identity and associated version.

**Boundary outcome.** A rejected media type creates no retrievable content.

```gherkin
Scenario: Store versioned binary content
  Given the clinical client has current authority in the selected scope
  When an authorized creation or replacement supplies accepted media
  Then Cadence Core will return the content identity and associated version

Scenario: Boundary case for store versioned binary content
  Given the clinical client has authority for the original interaction
  When the client submits a disallowed media type
  Then a rejected media type creates no retrievable content

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-739 Resolve a clinical attachment

[RECOMMENDED STANDARD] Governance baseline target for deployments where the control applies.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When a permitted parent references available content, Cadence Core shall return the authorized content or authorized access reference for that version.

**Boundary outcome.** Missing bytes and denied access follow the disclosed error policy.

```gherkin
Scenario: Resolve a clinical attachment
  Given the clinical client has current authority in the selected scope
  When a permitted parent references available content
  Then Cadence Core will return the authorized content or authorized access reference for that version

Scenario: Boundary case for resolve a clinical attachment
  Given the clinical client has authority for the original interaction
  When parent access is granted but the referenced content is restricted or unavailable
  Then missing bytes and denied access follow the disclosed error policy

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-740 Issue a limited content link

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Clinical client acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When the profile permits link issuance for authorized content, Cadence Core shall return a link limited to the selected content and lifetime.

**Boundary outcome.** An expired link yields no bytes.

```gherkin
Scenario: Issue a limited content link
  Given the clinical client has current authority in the selected scope
  When the profile permits link issuance for authorized content
  Then Cadence Core will return a link limited to the selected content and lifetime

Scenario: Boundary case for issue a limited content link
  Given the clinical client has authority for the original interaction
  When the client follows the link after its expiry
  Then an expired link yields no bytes

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-741 Report a content scan

[OBSERVED] Approved interaction or workflow evidence supports this capability. Deployment-specific limits require qualification.

**Authority and input.** Attachment operator acts under current operation and record scope. Evaluate applicable tenant, study, site, patient and blinding restrictions before returning data or allowing a durable effect.

**Requirement.** When authorized scanning is supported for the selected content version, Cadence Core shall return its pending or terminal assessment.

**Boundary outcome.** A scan of a prior version does not establish the current version outcome.

```gherkin
Scenario: Report a content scan
  Given the attachment operator has current authority in the selected scope
  When authorized scanning is supported for the selected content version
  Then Cadence Core will return its pending or terminal assessment

Scenario: Boundary case for report a content scan
  Given the attachment operator has authority for the original interaction
  When the operator requests scan evidence after the binary is replaced
  Then a scan of a prior version does not establish the current version outcome

Scenario: Request outside the permitted scope
  Given the requested object or operation is outside the caller's current authority
  When the caller attempts the interaction
  Then the outcome reveals zero restricted records, fields, counts or identifiers
  And no unauthorized change or success event occurs
```

## CORE-FEAT-784 Expose deferred export disposition

[OBSERVED] Deferred exchange lifecycle assertions support this outcome. Applicability follows the advertised capability, approved context and current policy.

**Authority and input.** Export client supplies or inspects the stated scope. Apply CORE-FEAT-728 to the operation and each disclosed value under applicable tenant, study, site, patient and blinding restrictions.

**Requirement.** Given an accepted export request or an authorized poll of its status reference, Cadence Core shall expose the status reference and its current permitted job disposition.

**Boundary outcome.** When the grant is withdrawn during preparation, polling reveals zero protected state or files.

```gherkin
Scenario: Expose deferred export disposition
  Given an accepted export request or an authorized poll of its status reference
  When a client submits an eligible export and subsequently polls its returned reference
  Then the poll identifies the same job and its recorded state

Scenario: Handle the boundary condition
  Given the applicable interaction context
  When the grant is withdrawn during preparation
  Then polling reveals zero protected state or files

Scenario: Enforce the current authority boundary
  Given the caller lacks the grant required for this interaction
  When the caller attempts the interaction
  Then zero protected records, attributes, counts or identifiers are disclosed
  And zero unauthorized state changes or success events occur
```
