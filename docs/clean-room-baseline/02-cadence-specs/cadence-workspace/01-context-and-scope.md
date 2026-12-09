# Context and scope

## 1. Goals and stakeholders

Cadence Workspace gives staff a consistent clinical task context and gives authorized authors a controlled path from form definition to release. Clinical and configuration state cross authority boundaries only through scoped service decisions.

| Actor | Goal and trust | Sensitive information |
| --- | --- | --- |
| Clinician | Authenticated staff operating under assigned permissions | Patient identity, visit and task data subject to clinical policy |
| Form author and catalog reader | Authenticated users with separate read and edit permissions | Scoped working or released definitions and authorized vocabulary |
| Reviewer and release operator | Privileged users with policy-assigned review or transition powers | Exact revision, approvals and attributed history |
| Deployment operator and contribution provider | Trusted for admitted configuration or component delivery under deployment policy | Effective settings and diagnostic details limited by operational authority |
| Clinical consumer | Independently authorized to select or retrieve eligible versions | Only the definition and metadata allowed for the requested use |

## 3. System context

```mermaid
flowchart LR
    Staff["Person · clinical staff"] -->|"Task and patient selection"| Work["System · Cadence Workspace"]
    Author["Person · author or release operator"] -->|"Definition, review and release commands"| Work
    Operator["Person · deployment operator"] -->|"Admitted declarations and settings"| Work
    Work -->|"Session, scope and privilege checks"| Identity["External system · identity and policy"]
    Work -->|"Authorized patient and visit requests"| Clinical["External system · clinical records"]
    Work -->|"Vocabulary lookups"| Terms["External system · terminology"]
    Work -->|"Revision and release commands"| Store["External system · authoritative version and audit services"]
    Steward["Person · record steward"] -->|"Identity, encounter and correction commands"| Work
    Admin["Person · delegated access administrator"] -->|"Admitted account commands"| Work
    Work <-->|"Authorized queue and outcome references"| Exchange["External system · clinical exchange and delivery"]
    Consumer["External system · clinical consumer"] -->|"Authorized version selection"| Work
```

Authority for clinical records remains with the clinical service. Authority for authentication, privilege and tenant policy remains with shared services. Workspace applies those outcomes to task selection, rendering and authoring. Location describes operational context. An authorized review, an authorized publication and a regulated signature represent distinct decisions. Administrative delegation, production capture, emergency unblinding and durable notifications have open ownership or support in WORK-AMB-703, WORK-AMB-705 and WORK-AMB-712.

| Additional actor | Goal and trust | Sensitive information |
| --- | --- | --- |
| Record steward | Privileged clinical maintenance within current patient and operation authority | Identity links, prior values and correction reasons |
| Access administrator | Privileged account management within effective delegation | Account security state and assignable roles |
| Integration consumer and authorized worker | Scoped service identity for admitted clinical, exchange or deferred operations | Only approved message content, outcomes and recipient metadata |

Clinical registration, capture, consolidation and correction apply when the clinical service interaction is exposed through Workspace. Provider participation and coded observations supplement the task context and the authoring model. Administrative admission remains an ownership decision in WORK-AMB-721. Exchange receipt and processing cross the integration boundary under WORK-AMB-717 and WORK-AMB-719.
