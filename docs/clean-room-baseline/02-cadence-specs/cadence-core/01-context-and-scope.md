# Context and scope

Terminology consumers and registry consumers use equivalent scope checks for concept searches, data element citations and release-bound reads. Vocabulary stewards exercise delegated decision authority for specific entitlements. External terminology and registry authorities supply separately versioned reference evidence. Access to a package and downstream reuse rights require distinct determinations under CORE-AMB-726.

Cadence Core maintains versioned study definitions and clinical resources, evaluates exchange conformance, and exposes evidence needed to review committed changes and qualify service restoration. Study design is owned by the study steward. Clinical record content is owned under the applicable tenant data policy.

| Actor | Trust and authority | Sensitive material |
| --- | --- | --- |
| Author or steward | Authenticated, explicit study write or disposition grant | Study design and restricted arms |
| Reviewer or auditor | Authenticated, scoped read or evidence grant | Historical definitions, actor and correction evidence |
| Clinical integration or delegated app | Verified service or delegated authority | Patient compartments, clinical payload and attachments |
| Runtime or recovery operator | Privileged operational policy and independent recovery approval | Controlled settings, backups and operational evidence |
| Notification consumer | Authorized destination with limited payload scope | Scoped version and event identity |

```mermaid
C4Context
  Person(steward, "Study steward", "Controls study definitions and amendments")
  Person(auditor, "Auditor", "Reconstructs authorized record history")
  Person(operator, "Runtime operator", "Qualifies readiness and recovery")
  System(core, "Cadence Core", "Study and clinical versioning, conformance and exchange")
  System_Ext(identity, "Identity authority", "Verified identity and delegated context")
  System_Ext(client, "Clinical integration", "FHIR resources and exchange jobs")
  System_Ext(validation, "Conformance authority", "Release-specific rule findings")
  System_Ext(receiver, "Authorized receiver", "Delivery acknowledgment")
  Rel(steward, core, "Submits and reviews study definitions")
  Rel(auditor, core, "Requests scoped evidence")
  Rel(operator, core, "Requests operational status and activation")
  Rel(core, identity, "Verifies authority across identity boundary")
  Rel(client, core, "Exchanges resources across tenant boundary")
  Rel(core, validation, "Requests validation across dependency boundary")
  Rel(core, receiver, "Delivers scoped committed events")
```

USDM and FHIR are separately profiled exchange surfaces. Patient or site operations require their own grants. Operator privileges confer no clinical record grant. Deployment applicability and shared ownership are pending decisions in the ambiguity register.
