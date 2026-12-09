# Information model and states

| Concept | Ownership, identity and cardinality |
| --- | --- |
| Principal and delegation | The identity authority owns each issuer-qualified principal. A principal can have zero or more client delegations. Each delegation binds one client and optional launch context to a scope set. |
| Scope grant | The scope owner grants one principal an operation in a declared tenant and applicable sponsor, study and site. A study belongs to one sponsor boundary in its tenant. A site can participate in multiple studies through separate study-site relationships. |
| Record and version | The record authority owns one logical record with one or more committed versions. A signature binds one individual signer and exactly one version. Each version can have multiple signatures and audit entries. |
| Disclosure | The study policy owner controls a decision for one requested subject scope. A decision records the applicable policy version and zero or more approvals. |
| Exchange identity | An authority owns identifiers within a namespace. A version can have multiple external mappings, each with a declared direction and profile. |
| Event and attempt | The producer owns one immutable event. A subscription can receive multiple attempts for that event. An acknowledgement applies to delivery under one subscription. |
| Correlation and locale | The telemetry owner governs opaque correlation. The UI owner governs supported locale and direction. Neither conveys clinical authority. |

For the set of protected records $R$ and authorization predicate $A$ for principal $p$, permitted query population is $R_p = \{r\in R\mid A(p,r)\}$. For query predicate $Q$, total is $|\{r\in R_p\mid Q(r)\}|$ before pagination. See PLAT-FEAT-702.

```mermaid
stateDiagram-v2
  [*] --> Active
  Active --> Expired: lifetime or inactivity
  Active --> Revoked: policy revocation
  Expired --> [*]
  Revoked --> [*]
```

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> AwaitingAcknowledgement: eligible attempt
  AwaitingAcknowledgement --> Acknowledged: valid acknowledgement
  AwaitingAcknowledgement --> Pending: retry eligible
  AwaitingAcknowledgement --> Failed: policy exhausted
  Pending --> Failed: authority lost
  Acknowledged --> [*]
  Failed --> [*]
```

| Transition | Guard and effect | Terminal behavior |
| --- | --- | --- |
| Session to Active | Accepted authentication and approved session policy | A subsequent sign-in establishes its own session |
| Active to Expired or Revoked | Validity boundary or effective revocation | Protected requests and refresh are evaluated under PLAT-FEAT-701 |
| Pending to AwaitingAcknowledgement | Current subscription eligibility and scope | Attempt deadline is set by declared policy |
| AwaitingAcknowledgement to Acknowledged or Failed | Valid acknowledgement or terminal policy outcome | Authorized replay creates a new attempt using the retained event identity |
| Record supersession | Authorized amendment and valid version precondition | The former version remains historical with its signatures |
| Emergency disclosure | Current policy gates and durable restricted audit | Routine projection remains blinded |
