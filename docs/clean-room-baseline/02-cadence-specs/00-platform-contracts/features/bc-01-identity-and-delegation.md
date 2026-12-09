# bc-01 Identity and delegated access

## PLAT-FEAT-701 Identity and delegated access

[RECOMMENDED STANDARD] The identity owner admits qualified OIDC issuers and binds SMART App Launch scope to the registered clinical client and launch context. Every workload has a separate identity. Authorization shall intersect verified issuer-qualified principal, current grant, client, launch context where relevant and resource scope. Missing or conflicting authority fails closed. Use PLAT-FEAT-702 for existence masking.

Require MFA for privileged humans and reauthentication for privileged changes. Access credentials expire no later than 5 minutes after issuance. Refresh credentials rotate on successful use, expire within 24 hours, and cannot extend a privileged session past 8 hours from authentication or past 15 minutes of inactivity. Reusing a consumed refresh credential shall revoke its refresh family. Interactive workload use and refresh require current grants.

For session, delegated duty or grant revocation at the authority's committed time $t$, every protected entry, refresh, deferred write commitment and disclosure shall enforce revocation no later than $t+1$ second. An available decision already indicating revocation is binding immediately. An authority assessment exceeding a one-second freshness bound or unable to establish currency fails closed. Exact-version clinical admission requires the current authoritative decision at commitment under the master trial journey.

### Acceptance criteria

```gherkin
Scenario: Delegated launch bound to a subject
  Given an admitted clinical client holds read authority only for subject A
  When it requests A and then attempts to read subject B
  Then A is returned in scope and B is denied without an existence signal

Scenario: Session inactivity cut-off
  Given a privileged operator has no activity for 15 minutes
  When the operator attempts a privileged change and refresh
  Then both require a new authentication and no protected effect occurs

Scenario: Revocation deadline across paths
  Given a site duty is revoked at 12:00:00 UTC with a still-valid access credential
  When a direct read and queued commitment are attempted at 12:00:01 UTC
  Then both are denied and no new write or disclosure occurs

Scenario: Stale authority fails closed
  Given the decision service cannot confirm current grant state within one second
  When a workload requests a protected export
  Then no export or protected metadata is returned

Scenario: Refresh credential reused
  Given a valid refresh credential was rotated on first use
  When a caller reuses that credential before its nominal expiry
  Then the refresh family is revoked and no replacement credential is issued
```
