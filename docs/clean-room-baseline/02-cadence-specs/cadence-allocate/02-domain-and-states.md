# Domain and states

| Concept | Shape and cardinality | Owner and invariant |
| --- | --- | --- |
| Tenant, study, site | Tenant owns many studies. Study owns many sites. | A protected action resolves exactly one tenant and study and any applicable site. |
| Design version | Study has many versions. Each binds one strategy contract, arms, capacity and factor domains. | Trial design owns configuration. At most one complete version is effective at a decision boundary. |
| Arm and relative weight | Effective design has at least two distinct arms with positive integer weights. | Target share is $p_i=w_i/\sum_j w_j$. Finite-sample criteria come from the strategy. |
| Covariate, level and stratum | Categorical or numeric factors each map a required value to one level. A stratum is the resulting tuple plus site when configured. | Zero factors and no site stratification give one pooled partition. Declare interval endpoint rules explicitly. |
| Enrollment, pseudonym and assignment | Enrollment belongs to one study, site and phase, with zero or one committed arm association. Pseudonym uniqueness is defined by policy. | One assignment per enrollment. Preserve original inputs and arm across corrections. Distinguish active records, retained history and occupied slots. |
| Grant and disclosure policy | Principal has grants for specific operations and scopes. Study policy governs treatment by actor, phase and surface. | Enrollment, audit and treatment disclosure confer independent powers. |
| Evidence | Ordered events with actor, subject, event and receipt times, decision/version references and reason where applicable. | Preserve prior values and restrict each projection. |

For every applicable bound $b$, require occupancy $o_b < C_b$ at commit. Pooled enrollment uses study and site limits. Factor pooling uses selected partition and site limits. Site stratification uses study and selected site-partition limits. Confirm explicit partition limits, interval boundaries and remaining capacity under ALLO-AMB-705.

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Test
    Test --> Test: reset
    Draft --> Live
    Test --> Live
    Live --> Locked
    Locked --> Live
    Live --> Archived
    Locked --> Archived
    Archived --> Archived: revise retention date
    Archived --> Live
    Archived --> Disposed
    Draft --> Removed
    Test --> Removed
    Disposed --> [*]
    Removed --> [*]
```

| Transition | Guard | Postcondition |
| --- | --- | --- |
| Start or reset test | Draft or test and setup authority | Empty test run under selected configuration |
| Go live | Draft or test, validation and applicable approval | One effective design and zero live visibility of test assignments |
| Lock or reopen | Current state and lifecycle grant permit action | Enrollment availability changes at transition boundary |
| Archive or revise retention date | Live, locked or archived, with applicable authority | Enrollment closed and date recorded |
| Reactivate | Eligible archive with authority | Live and archive date cleared |
| Dispose or remove | Archive retention and hold checks, or authorized removal of draft/test | Terminal for enrollment. Retained evidence remains subject to record policy. |

```mermaid
stateDiagram-v2
    [*] --> Assigned: admission and commit
    Assigned --> Assigned: reasoned correction
    Assigned --> Withdrawn: no capacity release
    Assigned --> Released: release capacity
    Withdrawn --> Released: authorized release
    Released --> [*]
```

| Transition | Guard | Postcondition |
| --- | --- | --- |
| Assign | Current authority, valid request, headroom and permitted arm | Commit exactly one assignment |
| Correct | Test or live with authority, valid replacement and reason | Preserve original arm and inputs |
| Withdraw | Permitted status, phase, authority and reason | Remove from active use, retain occupancy |
| Release | Eligible assigned or withdrawn record, authority and reason | Return occupancy once. Released is terminal for that record. |
| Refuse attempt | Input, authorization, capacity or strategy fails | Attempt ends with no clinical commit |
| Reconcile attempt | Current authority and a prior outcome is found | Return existing permitted evidence with no new decision |

Design versions progress from draft to approved to effective to superseded. Exact approval rules and amendment eligibility remain open. A superseded version is terminal for selection and remains available for reconstruction.
