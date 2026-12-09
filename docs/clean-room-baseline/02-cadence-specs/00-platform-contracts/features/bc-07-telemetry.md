# bc-07 Privacy-safe telemetry

## PLAT-FEAT-707 Privacy-safe telemetry

[RECOMMENDED STANDARD] The OpenTelemetry baseline specifies correlation and zero sensitive-value export. Complete coverage across signals and asynchronous paths is an adoption gap under PLAT-AMB-707.

The telemetry owner approves signal attributes, collector destinations and purpose. Services use opaque correlation identifiers independent of clinical identities and secret material. The export boundary covers event fields, free text, errors, metric dimensions and propagated metadata.

### Requirements

1. Each service shall correlate critical synchronous and asynchronous operations with privacy-safe identifiers across exported logs, traces and metrics where the signal supports correlation.
2. The telemetry boundary shall remove sensitive values and secrets from every exported signal and its metadata.
3. The telemetry boundary shall suppress any signal whose export payload fails the approved privacy policy.
4. The telemetry boundary shall restrict telemetry retrieval to authorized operational roles.

### Acceptance criteria

```gherkin
Feature: Privacy-safe telemetry

Scenario: Correlation across deferred work
  Given a synthetic interaction that queues work
  When the request and worker emit telemetry
  Then an authorized operator can correlate the interaction across the handoff

Scenario: Sensitive-value injection across signals
  Given synthetic secrets and clinical identifiers in headers, payloads and exception text
  When logs, traces and metrics are exported
  Then the exported signals and metadata contain zero occurrences of the restricted values

Scenario: Privacy control unavailable
  Given the export payload cannot be validated
  When export is attempted
  Then the signal is suppressed
```
