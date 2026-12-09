# Domain and states

| Term | Type and cardinality | Ownership and invariant |
| --- | --- | --- |
| Tenant | Scope with zero or more studies and clinical records | Explicit delegation is evaluated per operation |
| Study definition | Stable study identity with one or more revisions after registration | Sponsor-scoped study steward owns lifecycle |
| Revision | Immutable accepted study content and recording identity | A study has at most one current revision |
| Design and timeline | A revision contains zero or more designs as permitted by profile. A design contains zero or more timelines | A timeline refers to activities and timing within its declared revision scope |
| Resource and version | One FHIR logical identity with one or more accepted versions | Clinical record owner controls retention and deletion policy |
| Profile | Versioned compatibility, terminology and conformance rules | Exchange owner fixes the effective combination for each operation |
| Finding | Operation-specific validation result with location and classification | Bound to the exact candidate and effective profile |
| Audit evidence | Attributable action history with event and recording time | Quality policy governs access, integrity and retention |
| Clinical provenance | Lineage associated with a resource version | Distinct from access audit and signature |
| Signature | Signer, time and meaning linked to an exact record version | Applicable signing policy controls approval |
| Job | Scoped asynchronous batch or export with status and zero or more results | Acceptance transfers work to an authorized service. Current authorization governs result access |
| Event | One eligible committed occurrence with record version and scoped destination | A delivery attempt references an event and has an independent outcome |
| Terminology release | Publication identity for one effective authority snapshot | A release pin selects content independently of publication date |
| Concept identity | Terminology, release and code | A predecessor and a successor retain distinct identities and disposition evidence |
| Data element version | Versioned registry definition with zero or more permissible values | Item version, registry release and export date serve distinct purposes |
| Value meaning | Semantic identity associated with a permissible stored value | A display label can occur for multiple meanings |
| Vocabulary entitlement | Vocabulary-scoped grant held by an authorized consumer | Steward decisions and downstream terms govern distinct rights |
| Terminology package | Artifact bound to one release selection or one ordered pair of delta endpoints | Current entitlement and permitted owner or delegate govern retrieval |
| Capability | Operation family with qualified dependencies | Readiness depends on fresh evidence and may differ by family |

```mermaid
stateDiagram-v2
  [*] --> Candidate
  Candidate --> Current: authorized conforming registration
  Current --> Current: confirmed replay
  Current --> Historical: successor accepted
  Current --> Withdrawn: authorized disposition
  Historical --> [*]
  Withdrawn --> [*]
```

| Transition | Guard and effect | Terminal meaning |
| --- | --- | --- |
| Candidate to current | Authorization and conformance pass. Accept exact revision and record evidence | Rejected or indeterminate submissions leave the candidate uncommitted |
| Current to historical | Successor passes version and conformance guards. Original remains frozen | Historical for that revision |
| Current to withdrawn | Independent disposition authority and retention policy permit withdrawal | Terminal for ordinary discovery. Retain the regulated record, revisions and audit as read-only evidence. An applicable or unconfirmed hold blocks disposition |
| Clinical current to deleted | Supported FHIR deletion and policy permit it | No active representation. Version access follows retention and profile |

```mermaid
stateDiagram-v2
  [*] --> Accepted
  Accepted --> Running: current authority
  Running --> Completed: terminal results
  Running --> Failed: unrecoverable outcome
  Accepted --> Cancelled: cancellation wins
  Running --> Cancelled: stop remaining work
  Completed --> [*]
  Failed --> [*]
  Cancelled --> [*]
```

Completed exposes an authorized manifest or per-entry outcomes. Failure exposes a scoped diagnostic. Cancellation can preserve previously committed independent entries. Racing terminal transitions report the actual winning state. Reconciliation governs uncertain commit outcomes.

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> Granted: authorized steward approves
  Pending --> Closed: authorized steward declines
  Granted --> Revoked: authorized steward revokes
  Closed --> [*]
  Revoked --> [*]
```

A pending request confers zero package rights. A grant applies only to the specified consumer and vocabulary. Revocation affects the next selection, preparation check or retrieval governed by that entitlement. A ready terminology artifact may become unavailable while its authorized job history remains. Regeneration is a separate request with its own release selection and authorization.
