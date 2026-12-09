# Feature matrix

P0 covers safety, integrity or compliance. P1 covers core operations. P2 covers supporting capabilities. P3 covers optional enhancements.

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| ASSU-FEAT-701 | bc-01 Monitoring policy | Define the qualifying measure | [OBSERVED] | Risk manager | P1 | [ASSU-FEAT-701](features/bc-01-monitoring-policy.md) |
| ASSU-FEAT-702 | bc-01 Monitoring policy | Select denominator and unit | [OBSERVED] | Risk manager | P0 | [ASSU-FEAT-702](features/bc-01-monitoring-policy.md) |
| ASSU-FEAT-703 | bc-01 Monitoring policy | Select group and comparison method | [OBSERVED] | Analyst | P1 | [ASSU-FEAT-703](features/bc-01-monitoring-policy.md) |
| ASSU-FEAT-704 | bc-01 Monitoring policy | Configure severity and minimum support | [OBSERVED] | Risk manager | P0 | [ASSU-FEAT-704](features/bc-01-monitoring-policy.md) |
| ASSU-FEAT-705 | bc-02 Monitoring inputs and measures | Recognize input domains | [OBSERVED] | Data steward | P1 | [ASSU-FEAT-705](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-706 | bc-02 Monitoring inputs and measures | Project and convert fields | [OBSERVED] | Data steward | P1 | [ASSU-FEAT-706](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-707 | bc-02 Monitoring inputs and measures | Compose mapping declarations | [OBSERVED] | Data steward | P0 | [ASSU-FEAT-707](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-708 | bc-02 Monitoring inputs and measures | Link participants and groups | [OBSERVED] | Data steward | P0 | [ASSU-FEAT-708](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-709 | bc-02 Monitoring inputs and measures | Execute configured metrics | [OBSERVED] | Statistical programmer | P1 | [ASSU-FEAT-709](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-710 | bc-02 Monitoring inputs and measures | Prepare count and sum contributions | [OBSERVED] | Statistical programmer | P0 | [ASSU-FEAT-710](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-711 | bc-02 Monitoring inputs and measures | Calculate grouped rates | [OBSERVED] | Statistical programmer | P0 | [ASSU-FEAT-711](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-712 | bc-02 Monitoring inputs and measures | Evaluate statistical measures | [OBSERVED] | Statistical programmer | P1 | [ASSU-FEAT-712](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-713 | bc-02 Monitoring inputs and measures | Assemble distribution evidence | [OBSERVED] | Statistical programmer | P2 | [ASSU-FEAT-713](features/bc-02-monitoring-inputs-and-measures.md) |
| ASSU-FEAT-714 | bc-03 Signal evaluation and review | Derive a comparison score | [OBSERVED] | Analyst | P1 | [ASSU-FEAT-714](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-715 | bc-03 Signal evaluation and review | Classify directional risk | [OBSERVED] | Statistical programmer and central monitor | P0 | [ASSU-FEAT-715](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-716 | bc-03 Signal evaluation and review | Apply minimum accrual | [OBSERVED] | Statistical programmer and central monitor | P0 | [ASSU-FEAT-716](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-717 | bc-03 Signal evaluation and review | Combine weighted indicator results | [OBSERVED] | Statistical programmer and central monitor | P1 | [ASSU-FEAT-717](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-718 | bc-03 Signal evaluation and review | Select indicator evidence cohorts | [OBSERVED] | Statistical programmer and central monitor | P1 | [ASSU-FEAT-718](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-719 | bc-03 Signal evaluation and review | Consolidate results and metadata | [OBSERVED] | Central monitor and study risk reviewer | P1 | [ASSU-FEAT-719](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-720 | bc-03 Signal evaluation and review | Select comparison snapshots | [OBSERVED] | Central monitor and study risk reviewer | P1 | [ASSU-FEAT-720](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-721 | bc-03 Signal evaluation and review | Calculate result changes | [OBSERVED] | Central monitor and study risk reviewer | P1 | [ASSU-FEAT-721](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-722 | bc-03 Signal evaluation and review | Render monitoring review views | [OBSERVED] | Central monitor and study risk reviewer | P2 | [ASSU-FEAT-722](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-723 | bc-03 Signal evaluation and review | Review and export evidence listings | [OBSERVED] | Central monitor and study risk reviewer | P0 | [ASSU-FEAT-723](features/bc-03-signal-evaluation-and-review.md) |
| ASSU-FEAT-724 | bc-04 Documents and records | Draft identification | [OBSERVED] | Author | P1 | [ASSU-FEAT-724](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-725 | bc-04 Documents and records | Independent review | [OBSERVED] | Designated reviewer | P0 | [ASSU-FEAT-725](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-726 | bc-04 Documents and records | Authorized release and training assessment | [OBSERVED] | Quality-authorized releaser | P0 | [ASSU-FEAT-726](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-727 | bc-04 Documents and records | Periodic and external reference review | [OBSERVED] | Process owner or quality representative | P1 | [ASSU-FEAT-727](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-728 | bc-04 Documents and records | Obsolete and superseded document archival | [OBSERVED] | Quality representative | P0 | [ASSU-FEAT-728](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-729 | bc-04 Documents and records | Record authorship and creation | [OBSERVED] | Record author | P1 | [ASSU-FEAT-729](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-730 | bc-04 Documents and records | Conditional record review | [OBSERVED] | Designated record reviewer | P0 | [ASSU-FEAT-730](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-731 | bc-04 Documents and records | Assessed minor correction | [OBSERVED] | Record author under process policy | P0 | [ASSU-FEAT-731](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-732 | bc-04 Documents and records | Replacement and prior-record archival | [OBSERVED] | Process owner | P0 | [ASSU-FEAT-732](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-733 | bc-04 Documents and records | Retention and historical retrieval | [INFERRED: Medium] | Records custodian and authorized reviewer | P0 | [ASSU-FEAT-733](features/bc-04-documents-and-records.md) |
| ASSU-FEAT-734 | bc-05 Quality change and corrective action | Change request and origin | [OBSERVED] | Change requester and process owner | P1 | [ASSU-FEAT-734](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-735 | bc-05 Quality change and corrective action | Impact and external assessment | [OBSERVED] | Quality manager and risk reviewer | P0 | [ASSU-FEAT-735](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-736 | bc-05 Quality change and corrective action | Requirements and risk traceability | [OBSERVED] | Process owner and risk reviewer | P0 | [ASSU-FEAT-736](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-737 | bc-05 Quality change and corrective action | Verification and release disposition | [OBSERVED] | Release authority and designated risk approver | P0 | [ASSU-FEAT-737](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-738 | bc-05 Quality change and corrective action | Issue intake and escalation | [OBSERVED] | Reporter and quality manager or delegate | P0 | [ASSU-FEAT-738](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-739 | bc-05 Quality change and corrective action | Immediate containment | [OBSERVED] | Quality manager and safety officer | P0 | [ASSU-FEAT-739](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-740 | bc-05 Quality change and corrective action | Investigation and action risk | [OBSERVED] | Quality manager and subject matter contributor | P0 | [ASSU-FEAT-740](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-741 | bc-05 Quality change and corrective action | Action ownership and deadlines | [OBSERVED] | Quality manager and action assignee | P1 | [ASSU-FEAT-741](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-742 | bc-05 Quality change and corrective action | Implementation verification | [OBSERVED] | Quality manager or permitted delegate | P0 | [ASSU-FEAT-742](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-743 | bc-05 Quality change and corrective action | Effectiveness review and closure | [OBSERVED] | Quality manager or permitted delegate | P0 | [ASSU-FEAT-743](features/bc-05-quality-change-and-corrective-action.md) |
| ASSU-FEAT-744 | bc-06 Quality oversight | Risk-informed audit planning | [OBSERVED] | Quality manager and audit lead | P1 | [ASSU-FEAT-744](features/bc-06-quality-oversight.md) |
| ASSU-FEAT-745 | bc-06 Quality oversight | Audit findings and report sign-off | [OBSERVED] | Audit lead, area lead and quality manager | P0 | [ASSU-FEAT-745](features/bc-06-quality-oversight.md) |
| ASSU-FEAT-746 | bc-06 Quality oversight | Audit follow-up and effectiveness | [OBSERVED] | Quality manager and audit team | P0 | [ASSU-FEAT-746](features/bc-06-quality-oversight.md) |
| ASSU-FEAT-747 | bc-06 Quality oversight | Management review and assigned measures | [OBSERVED] | Management, quality manager and process owners | P1 | [ASSU-FEAT-747](features/bc-06-quality-oversight.md) |
| ASSU-FEAT-748 | bc-07 Intended use and process risk | Register system scope | [OBSERVED] | System owner | P1 | [ASSU-FEAT-748](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-749 | bc-07 Intended use and process risk | Classify intended use | [OBSERVED] | System owner | P1 | [ASSU-FEAT-749](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-750 | bc-07 Intended use and process risk | Record quality impact | [OBSERVED] | System owner, risk assessor | P0 | [ASSU-FEAT-750](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-751 | bc-07 Intended use and process risk | Baseline intended-use revisions | [RECOMMENDED STANDARD] | System owner | P0 | [ASSU-FEAT-751](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-752 | bc-07 Intended use and process risk | Describe process failure impact | [INFERRED: Medium] | Risk assessor | P0 | [ASSU-FEAT-752](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-753 | bc-07 Intended use and process risk | Classify policy-scored risk | [OBSERVED] | Risk assessor | P0 | [ASSU-FEAT-753](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-754 | bc-07 Intended use and process risk | Explain the risk decision | [OBSERVED] | Risk assessor, verification reviewer | P0 | [ASSU-FEAT-754](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-755 | bc-07 Intended use and process risk | Flag below-threshold direct use | [OBSERVED] | Risk assessor, verification reviewer | P1 | [ASSU-FEAT-755](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-756 | bc-07 Intended use and process risk | Identify reassessment scope | [RECOMMENDED STANDARD] | Risk assessor, system owner | P0 | [ASSU-FEAT-756](features/bc-07-intended-use-and-process-risk.md) |
| ASSU-FEAT-757 | bc-08 Assurance execution and evidence | Select proportionate assurance | [INFERRED: Medium] | Risk assessor, verification reviewer | P0 | [ASSU-FEAT-757](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-758 | bc-08 Assurance execution and evidence | Record scripted outcomes | [OBSERVED] | Assurance executor, verification reviewer | P0 | [ASSU-FEAT-758](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-759 | bc-08 Assurance execution and evidence | Record exploratory work | [OBSERVED] | Assurance executor, verification reviewer | P1 | [ASSU-FEAT-759](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-760 | bc-08 Assurance execution and evidence | Associate regression with assessed use | [RECOMMENDED STANDARD] | Assurance executor, verification reviewer | P0 | [ASSU-FEAT-760](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-761 | bc-08 Assurance execution and evidence | Capture objective evidence | [OBSERVED] | Assurance executor, evidence custodian | P0 | [ASSU-FEAT-761](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-762 | bc-08 Assurance execution and evidence | Bind evidence to execution | [RECOMMENDED STANDARD] | Evidence custodian, verification reviewer | P0 | [ASSU-FEAT-762](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-763 | bc-08 Assurance execution and evidence | Assess evidence integrity and completeness | [RECOMMENDED STANDARD] | Evidence custodian, verification reviewer | P0 | [ASSU-FEAT-763](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-764 | bc-08 Assurance execution and evidence | Package readable evidence | [RECOMMENDED STANDARD] | Evidence custodian, verification reviewer | P1 | [ASSU-FEAT-764](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-765 | bc-08 Assurance execution and evidence | Reconcile contradictory claims | [RECOMMENDED STANDARD] | Verification reviewer | P0 | [ASSU-FEAT-765](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-766 | bc-08 Assurance execution and evidence | Review issues through verified closure | [INFERRED: Medium] | Issue owner, verification reviewer, QA lead | P0 | [ASSU-FEAT-766](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-767 | bc-08 Assurance execution and evidence | Summarize per-use coverage and exceptions | [RECOMMENDED STANDARD] | Verification reviewer, QA lead | P0 | [ASSU-FEAT-767](features/bc-08-assurance-execution-and-evidence.md) |
| ASSU-FEAT-768 | bc-09 Release disposition | Record residual-risk disposition | [RECOMMENDED STANDARD] | QA lead, risk assessor | P0 | [ASSU-FEAT-768](features/bc-09-release-disposition.md) |
| ASSU-FEAT-769 | bc-09 Release disposition | Determine release or reassessment status | [RECOMMENDED STANDARD] | QA lead | P0 | [ASSU-FEAT-769](features/bc-09-release-disposition.md) |
