# Context and scope

Cadence Assure supports trial monitoring, controlled quality operations and assurance of software intended use. The module evaluates study evidence against approved analytical policies and records the basis for quality decisions. It preserves the scope, revision and authority of each determination so reviewers can reconstruct it after data or policy changes.

## Stakeholders and trust boundaries

| Actor | Goal and granted authority | Scope and sensitivity |
| --- | --- | --- |
| Data steward and statistical analyst | Validate input declarations and produce attributable monitoring runs | Assigned tenant and study. Participant-linked evidence and allocation-sensitive attributes require separate authorization. |
| Central monitor and sponsor quality owner | Review trends and departures, determine follow-up responsibility | Assigned study and site boundary. Blinded reviewers see only approved fields, counts and exports. |
| Process owner, author and records custodian | Create controlled drafts, maintain revisions, retrieve retained records | Authorized process and tenant. Custody and disposition authority follow record policy. |
| Independent reviewer, QA and regulatory authority delegate | Verify evidence and decide release, escalation or acceptance | Explicit process, system or study authority. Independent review and signature assurance apply under approved policy. |
| Audit lead, management and action owner | Review findings, assign action and verify follow-up | Assigned audit area or case. Management measures use scoped evidence. |
| System owner, risk assessor and assurance executor | Maintain intended use, assess process risk and record verification | Tenant and system scope. Scope and required controls can also reference a study. |
| External assessor and inspection reader | Return assessment evidence or retrieve authorized readable copies | Individually scoped handoff. Review access confers no authority to alter Assure records. |

## C4 level 1 context

```mermaid
C4Context
  title Cadence Assure system context
  Person(monitor, "Monitor and statistician", "Configure studies and review scoped results")
  Person(quality, "Quality and assurance staff", "Review controlled records and make decisions")
  System(assure, "Cadence Assure", "Monitoring, quality controls and assurance evidence")
  System_Ext(data, "Authorized evidence providers", "Clinical extracts and verification artifacts")
  System_Ext(platform, "Shared platform services", "Identity, scope, audit, signatures, exchange and notifications")
  System_Ext(review, "External assessment and oversight", "Scoped referral, decision and readable copy")
  Rel(monitor, assure, "Submits policies and reviews results")
  Rel(quality, assure, "Records evidence and controlled decisions")
  Rel(data, assure, "Supplies authorized inputs")
  Rel(assure, platform, "Resolves authority and requests shared controls")
  Rel(assure, review, "Exchanges approved referrals and evidence")
```

Assure owns analytical definitions, results, quality cases, intended-use assessments and their decision history. Owning evidence systems retain primary source custody unless a documented transfer grants custody to Assure. Study design and clinical data exchange profiles, delivery commitments and regulated platform controls require the owner decisions in ASSU-AMB-723 through ASSU-AMB-728. Automated conversion of a statistical signal into a regulatory determination is outside demonstrated scope.
