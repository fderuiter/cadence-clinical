# Context and scope

The platform establishes common trust, integrity and exchange behavior for the ten products. Product owners register interaction surfaces, owning authorities, regulated record classes, accessibility scope and deployment exceptions. Scope and blinding restrictions apply across every trust crossing.

| Actor | Authority and sensitivity |
| --- | --- |
| Study user or signer | Individual identity with current study role. Blinded unless study policy grants disclosure. |
| Emergency requester and approver | Explicit policy assignment. Disclosure is limited to the authorized subject and recipients. |
| Application or workload | Registered identity with delegated or service authority. Clinical fields depend on grant and context. |
| Auditor and assurance owner | Scoped evidence review and applicability decisions. Blinding applies independently. |
| Operations and UI owners | Operational and presentation controls. Operational access carries only the approved telemetry projection. |
| Exchange peer and subscriber | External trust boundary with registered identity, accepted versions and subscriber scope. |

```mermaid
C4Context
  Person(user, "Study user or signer", "Scoped clinical interactions")
  Person(reviewer, "Authorized reviewer", "Evidence and operational review")
  System(platform, "Cadence shared platform", "Trust, governance and exchange contracts")
  System_Ext(identity, "Identity provider", "Federated identity assertions")
  System_Ext(products, "Product surfaces", "Domain bindings and policy inputs")
  System_Ext(peer, "Exchange and subscriber systems", "Versioned payloads and acknowledgements")
  Rel(user, platform, "Acts under delegated authority")
  Rel(reviewer, platform, "Retrieves scoped evidence")
  Rel(platform, identity, "Validates federated identity")
  Rel(products, platform, "Applies shared controls")
  Rel(platform, peer, "Exchanges authorized data")
```
