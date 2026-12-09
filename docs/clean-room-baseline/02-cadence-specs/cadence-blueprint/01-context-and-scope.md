# Context and scope

## Mission and intended use

Specify a clinical study design, reuse governed definitions, and provide version-specific design artifacts for review, publication and amendment. The boundary ends at the design handoff. Participant records, enrollment, visit execution, trial conduct and submission assembly are excluded. Protocol content, capture metadata, tabulation definitions and observational design metadata are inputs to downstream tools. Observational cohort computation, comparative analysis and research results are external responsibilities pending ownership decisions under BLUE-AMB-726.

## Stakeholders

| Actor | Trust and purpose | Sensitive access |
| --- | --- | --- |
| Study designer | Authenticated study writer who defines population, objectives, structure and schedules | Draft activities and arms may reveal allocation design. Study membership and blinded projections are open under BLUE-AMB-706. |
| Standards steward | Authenticated library writer who maintains and approves definitions and manages release packages | Library write privilege and study write privilege are separately described. Study overrides require study authority. |
| Reviewer | Authenticated reader who evaluates versions and change history | Read-only access is documented. Independent review authority and permissible blinded views are open. |
| Publisher | Authenticated persona who prepares design snapshots and outputs | Separate publication grants and approval gates are open under BLUE-AMB-703. |
| Researcher | Authenticated author or reader of observational design metadata within the permitted research scope | Access to a definition and access to a research source require independent decisions. |
| Transfer operator | Privileged actor for study package and terminology operations | Large payloads can contain unpublished design. Transfer authorization granularity is unverified. |
| Integration consumer | External principal retrieving design artifacts and read-only reports | The requested study, version and permitted attributes define the prospective exposure boundary. |

## C4 level 1 system context

```mermaid
flowchart LR
    Designer["Person · Study designer"]
    Steward["Person · Standards steward"]
    Review["People · Reviewer and publisher"]
    Operator["Person · Transfer operator"]
    Design["System · Blueprint"]
    Identity["External system · Identity authority"]
    Standards["External system · Standards publisher"]
    Consumer["External system · Design consumer"]
    Protocol["External system · Protocol authoring"]
    Designer -->|Draft definition and schedule| Design
    Steward -->|Definitions and release selection| Design
    Review -->|Version requests and release actions| Design
    Operator -->|Authorized package transfer| Design
    Identity -->|Identity and access claims| Design
    Standards -->|Versioned terminology packages| Design
    Design -->|Versioned structured design and collection metadata| Consumer
    Researcher["Person · Observational researcher"] -->|Expressions and cohort criteria| Design
    Design -->|Saved observational design and selected definition references| Research["External system · Research execution"]
    Design -->|Protocol content and schedule projection| Protocol
```

[OBSERVED] User guides and interaction descriptions cover authoring, library maintenance, history, read-only reporting and design exchange. Authorization descriptions distinguish study and library writes. External identity claims, package intake and artifact delivery cross trust boundaries. The operational workflow descriptions identify operator-initiated transfer. An event subscriber contract is unconfirmed.

The design owns the study and its versions. The library owns shared definition versions and catalogue packages. Exchange consumers own downstream interpretation and acceptance. Import, publication and history obligations are linked in [workflows and contracts](04-workflows-and-contracts.md). Tenant attribution, sponsor delegation and isolation across all projections require the verification in BLUE-NFR-701.
