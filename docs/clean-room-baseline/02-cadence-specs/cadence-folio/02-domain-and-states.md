# Domain and states

| Term | Meaning, ownership and cardinality |
| --- | --- |
| Study status | The current result of an authorized administrative transition on one registered study. Downstream eligibility and lifecycle finality remain open under FOLI-AMB-718. |
| Tenant, study, site | Each Folio study belongs to one tenant. A study has zero or more linked Cadence Atlas-owned sites. Folio owns separately versioned local capture configuration only. A scoped role grants named actions at a study or site. Active scope narrows eligible access. |
| Capture definition | A released version defines visit kinds, form assignments, item groups, items, codes, units, rules and order. A new default does not rebind an existing instance. |
| Screening, eligibility, consent | A study candidate may have multiple attributable assessments. Eligibility is the reasoned disposition. Consent applicability selects the effective approved version and the candidate's recorded disposition at a specified time. |
| Participant | Enrolled clinical subject with a stable internal identity, one study and an authorized site association. The study identifier is unique within that study and can have an attributable correction. |
| Schedule and appointment | A schedule uses an approved anchor and protocol version. It has planned appointments. An attendance outcome links an actual visit to its appointment. An unscheduled visit needs no appointment. |
| Visit occurrence | A single actual or capture-addressable occurrence under one participant and visit kind. Repeat identity is independent of date and display order. |
| Form assignment, instance, and row | An assignment supplies context-specific defaults and obligations. An instance belongs to one occurrence and definition version. An instance has zero or more group rows, with distinct identities for repetitions. Same-form repeat scope is pending. |
| Answer and disposition | A typed response may carry code, unit and precision. A missing disposition records absence and reason independently of an answer. |
| Draft, accepted version, correction | A draft is resumable. A submitted version is authoritative after acceptance. A correction makes a successor version and leaves historical evidence recoverable. |
| Discrepancy | One issue thread refers to a scoped clinical target and contains assignments, responses and review decisions. An unavailable target has a distinct disposition. |
| Verification, reviewer validation, attestation, protection | Independent dimensions. Verification records comparison with source. Validation is a reviewer decision. Attestation is a signature with a declared meaning. Protection gates clinical mutations at commit. |
| Run and artifact | A run has one operation identity, a bound scope, outcome and result units. An artifact is a generated projection with a recorded selection and controlled retrieval. |

Scope follows every reference from participant to occurrence, instance, row and answer. A reference cannot authorize access. Acceptance, clinical completeness, source verification, signature and synchronization state are independent.

```mermaid
stateDiagram-v2
    state "Participation" as Participation {
        [*] --> Screening
        Screening --> Enrolled: eligibility and consent policy allow enrollment
        Enrolled --> ScheduleActive: permitted anchor
        ScheduleActive --> ScheduleEnded: permitted cessation
    }
    state "Deferred exchange" as DeferredExchange {
        [*] --> Queued
        Queued --> Cancelled: authorized cancellation while eligible
        Queued --> Running: job starts
        Running --> Finished: outcome recorded
    }
    state "Appointment" as Appointment {
        [*] --> Planned
        Planned --> Attended: accepted actual date
        Planned --> Missed: policy permits
        Missed --> Planned: authorized reversal
    }
    state "Capture" as Capture {
        [*] --> Draft
        Draft --> Submitted: required validation passes
        Submitted --> Submitted: reasoned versioned correction
    }
    state "Discrepancy" as Discrepancy {
        [*] --> Open
        Open --> Responded: authorized response
        Responded --> Responded: further response
        Open --> Proposed: authorized proposal
        Responded --> Proposed: authorized proposal
        Proposed --> Closed: authorized closure decision
        Open --> Closed: reviewer decision when policy permits
        Responded --> Closed: reviewer decision
    }
```

| Transition | Guard and effect | Terminal condition |
| --- | --- | --- |
| Screening to enrollment | Protocol criteria, consent applicability, study-unique identifier and site authority. | Screening persists. |
| Active to ended | Permitted cessation date relative to recorded clinical chronology. | Prior appointments and occurrences remain available. Restart policy is open. |
| Planned to attended or missed | Applicable date and outcome policy. A correction to a missed outcome retains its earlier evidence. | Treat attendance and missed as dispositions subject to controlled change. |
| Draft to submitted | Occurrence, effective definition and mandatory response checks pass. | Each accepted version is immutable. The instance can receive a successor. |
| Queued to cancelled | Cancellation accepted while queued and eligible. | That scheduled trigger cannot start the job. Running-job eligibility remains open. |
| Open or responded to proposed | Proposal authority and eligible thread. | The proposal awaits review. |
| Responded to closed | A closure-authorized reviewer records a decision and reviewed basis. | Same-thread reopening versus linked successor remains open. |

If the protocol expresses a target offset $o_i$ and window offsets $l_i,u_i$ against anchor $a$, compute the target $t_i=a+o_i$ and apply the configured comparison with $a+l_i$ and $a+u_i$ in the approved calendar unit. Boundary inclusion and adjacent-visit restrictions are explicit protocol inputs. Completeness distinguishes required and submitted $R\cap S$, outstanding $R\setminus(S\cup J)$, and justified missing $(R\cap J)\setminus S$, where $R$ is the applicable required set, $S$ the submitted set and $J$ the justified-missing set. The policy for counting justification toward completion remains open.
