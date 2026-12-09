# Context and scope

Cadence Vigil supports safety operations from structured intake through case maintenance, validation and local preparation of individual case safety reports. Duplicate review and content-bound disclosure have evidence for synthetic workflows. Intended regulatory use, jurisdiction and production profiles await owner decisions.

| Actor | Responsibility | Trust and sensitivity |
| --- | --- | --- |
| Case processor | Capture and correct report facts | Restricted patient, reporter, clinical and narrative access |
| Medical reviewer | Inspect case and derived view | Scoped clinical access subject to study blinding |
| Exchange operator | Prepare exchange document | Recipient, version and purpose determine allowed projection |
| Terminology operator | Supply controlled reference releases | Administrative authority over reference data |
| Safety analyst and data steward | Review synthetic pairs and manage disclosure evidence | Restricted exact artifacts and mappings |
| Disclosure reviewer | Resolve findings and approve current synthetic candidate | Approval authority and identity assurance require policy |
| Platform services | Supply common trust controls | Scoped identity, tenant and study context |

```mermaid
C4Context
  Person(processor, "Case processor", "Maintains reports")
  Person(reviewer, "Medical reviewer", "Examines case facts")
  Person(exchange, "Exchange operator", "Prepares local exchange")
  Person(analyst, "Safety analyst and steward", "Assess pairs and control disclosure")
  Person(terms, "Terminology operator", "Supplies reference releases")
  System(vigil, "Cadence Vigil", "Safety intake, maintenance and local reporting")
  System_Ext(trust, "Platform services", "Candidate shared trust and integration responsibilities")
  System_Ext(receiver, "Safety receiver", "Potential downstream handoff")
  Rel(processor, vigil, "Submits sensitive report content")
  Rel(reviewer, vigil, "Requests selected case view")
  Rel(exchange, vigil, "Requests local XML")
  Rel(analyst, vigil, "Submits synthetic pair and disclosure evidence")
  Rel(terms, vigil, "Loads controlled vocabulary")
  Rel(vigil, trust, "Requires scoped identity and accountability")
  Rel(exchange, receiver, "Potential controlled handoff")
```

Regulatory transmission, surveillance schedules, automatic case merges and causal judgments are unsupported. See VIGI-AMB-706 and VIGI-AMB-716.
