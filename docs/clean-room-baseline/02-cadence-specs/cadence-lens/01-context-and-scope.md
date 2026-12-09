# Context and scope

Lens preserves the association between the clinical subject, acquisition source, authorized clinical context and released record across imaging, laboratory and telemetry workflows. It serves research operations and authorized exchange. Deployment owners determine intended use and jurisdiction under LENS-AMB-715.

| Actor | Trust and scope | Information sensitivity |
| --- | --- | --- |
| Participant | Authenticated self and active enrollment | Own collection disclosure and source status |
| Modality, device or partner service | Admitted service identity with explicit operation and resource scope | Minimum identifiers and observations required by the exchange |
| Intake and bench workers | Authorized staff within study, site and operational unit | Specimen and capture details under the effective policy |
| Reviewer and supervisor | Delegated stage-specific authority | Images, work queues, results and reasons subject to blinding |
| Report recipient | Scoped recipient identity | Permitted issued versions and related notices |
| Steward, administrator and auditor | Independently delegated operational, configuration or evidence authority | Controlled scope and privacy-safe diagnostics |

```mermaid
C4Context
  Person(participant, "Participant", "Enrollment and source status")
  Person(staff, "Clinical and research staff", "Intake, review and publication")
  Person(auditor, "Auditor", "Controlled evidence review")
  System(lens, "Cadence Lens", "Imaging, laboratory and telemetry records")
  System_Ext(partner, "Acquisition and exchange partners", "Admitted modalities, devices and clinical recipients")
  System_Ext(platform, "Shared Cadence services", "Proposed identity, scope, audit, signatures, interoperability and notices")
  Rel(participant, lens, "Enrollment context and authorized telemetry")
  Rel(staff, lens, "Scoped clinical work and decisions")
  Rel(auditor, lens, "Scoped request for custody evidence")
  Rel(partner, lens, "Profile-bound objects, orders, results and acknowledgements")
  Rel(lens, platform, "Proposed authority and evidence interactions")
```

Every external interaction crosses an authority boundary. Lens retains domain custody, identifier associations, eligibility and versioned subject records. Proposed shared responsibilities and compatibility conditions are in LENS-AMB-712 through LENS-AMB-718.
