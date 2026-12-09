# bc-02 Sponsor, study and site isolation

## PLAT-FEAT-702 Sponsor, study and site isolation

[INFERRED: High] Scoped roles, retrieval, exports and authorization-filtered search counts have supporting assertions. Deferred reauthorization and uniform existence masking are [RECOMMENDED STANDARD]. Cross-scope and queued delegation decisions are open under PLAT-AMB-702.

The scope owner maintains grants by tenant, sponsor, study, site and operation. A product declares the applicable dimensions per record, including explicitly study-wide records. Scope selection provides context. Authority comes from the current grant.

### Requirements

1. The service shall deny operations by default when an applicable scope or operation grant is missing.
2. The read boundary shall restrict records, attachments and nested references to the caller's effective scope.
3. The write boundary shall validate the target and each protected referenced entity against effective scope before commit.
4. The query boundary shall compute search results, counts and facets over the authorized population before pagination.
5. The export boundary shall apply effective scope to the exported projection.
6. The deferred worker shall reauthorize the recorded principal or explicitly delegated workload at execution.
7. The disclosure boundary shall reauthorize delivery and retrieval of deferred results.
8. The service shall give equivalent external outcomes for a missing resource and an out-of-scope resource when existence is protected.

### Acceptance criteria

```gherkin
Feature: Sponsor, study and site isolation

Scenario: Search with restricted matches
  Given three readable matches and two restricted matches
  When the caller requests a one-row page with a total and facets
  Then the total is three and the facets reflect only the three readable matches

Scenario: Cross-site reference in an otherwise permitted write
  Given write access to one site and no access to a second site
  When the caller attaches a reference to a record in the second site
  Then the write has no committed effect and reveals no protected existence

Scenario: Access revoked during export
  Given an export requested under a grant that has since been withdrawn
  When the worker executes or the caller retrieves an already prepared export
  Then no restricted bytes are disclosed
```
