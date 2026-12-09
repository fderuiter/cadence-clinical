# Context and scope

Cadence Atlas coordinates study setup, roles and rosters, operational screening and visits, document review and regulated evidence custody. Its external interactions support the authorized sponsor, investigator and inspection functions defined for a deployment. The quality owner and trial records custodian determine intended use and which records are regulated.

| Actor | Responsibility and trust boundary |
| --- | --- |
| Study administrator and roster coordinator | Privileged study config and assigned staffing scope. Access to allocation values requires separate authority. |
| Recruiter and scheduler | Scoped participation, screening and visit operations. Routine outcomes remain blinded. |
| Monitor and disclosure operator | Read scoped oversight projections. Dedicated reasoned disclosure requires an independent grant. |
| Contributor, reviewer and custodian | Submit, decide or retain trial-file versions according to delegated authority and applicable segregation policy. |
| Inspector | Recipient of separately authorized records or approved copies, with scoped disclosure. |
| Service identity | Narrow exchange, deferred work or notification authority with attributable operation identity. |

```mermaid
C4Context
    title Cadence Atlas context
    Person(staff, "Study staff and monitors")
    Person(records, "Contributors, reviewers and custodians")
    Person(inspector, "Authorized inspector")
    System(operations, "Cadence Atlas", "Trial operations, governed documents and custody")
    System_Ext(identity, "Shared identity and tenancy", "Principals and effective scopes")
    System_Ext(evidence, "Shared audit and signing", "Attribution and verification")
    System_Ext(spine, "Study design and health exchange", "Versioned identifiers and profiles")
    System_Ext(notify, "Shared notifications", "Scoped delivery")
    Rel(staff, operations, "Study operations, reporting and disclosure")
    Rel(records, operations, "File, review and retain evidence")
    Rel(operations, inspector, "Authorized record access and released copies")
    Rel(operations, identity, "Resolve identity, authority and tenant boundary")
    Rel(operations, evidence, "Record attributable transitions and verify signatures")
    Rel(operations, spine, "Resolve exchange context when a profile is approved")
    Rel(operations, notify, "Submit eligible roster and review notices")
```

Cadence Atlas owns local study operations, filing rules, version selection, review, and custody projections. Shared contract ownership and compatibility checks are pending in [the decision register](07-audit-and-ambiguities.md). Treatment assignment generation, primary clinical data capture, safety submissions, imaging exchange and quality-system management are outside this module.
