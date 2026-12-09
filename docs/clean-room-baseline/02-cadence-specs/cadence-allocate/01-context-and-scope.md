# Context and scope

## arc42 1 · Mission and goals

Assign an eligible enrollment to one protocol arm at a reproducible decision boundary. Preserve assignment integrity under refiling, concurrent requests and uncertain delivery. Conceal treatment and prospective allocations under study policy, with narrowly authorized emergency disclosure.

| Actor | Authority and sensitivity |
| --- | --- |
| Statistician and study administrator | Scoped configuration and lifecycle authority. Arm design can be visible. Participant treatment requires a separate grant. |
| Site staff and integration | Scoped enrollment or retrieval. Default projection excludes treatment for blinded roles. |
| Emergency clinician and policy approver | High-assurance, subject-specific disclosure under sponsor policy. |
| Monitor and records reviewer | Scoped reports, evidence and retention review. Audit authority and treatment disclosure are independent. |
| Sponsor quality and blinding owners | Approve intended use, activation evidence and policy. Review emergency outcomes. |

## arc42 3 · C4 level 1 context

```mermaid
flowchart LR
    S[Statistician and study administrator] -->|Design and activation| A[Cadence Allocate]
    E[Site staff and scoped integration] -->|Pseudonym and covariates| A
    A -->|Permitted enrollment outcome| E
    C[Emergency clinician] -->|Scoped reasoned request| A
    A -->|Authorized assignment| C
    M[Monitor and records reviewer] <-->|Scoped filters and evidence| A
    A <-->|Identity and scoped authority| I[Shared identity and tenancy]
    A <-->|Versioned approval and record evidence| R[Shared audit and signatures]
    A <-->|Study design and identifier bindings| D[Shared clinical interoperability]
    A -->|Eligible operational notice| N[Shared notifications]
```

Each exchange crosses an authority boundary. Allocation owns decision inputs, capacity, assignments and disclosure projections. Shared dependencies in the diagram are proposed ownership interfaces documented in ALLO-AMB-711 through ALLO-AMB-715. Clinical care, supply and eligibility adjudication remain with study operations.
