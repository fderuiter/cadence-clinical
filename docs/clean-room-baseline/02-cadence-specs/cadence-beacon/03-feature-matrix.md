# Feature matrix

P0 covers safety, integrity and compliance. P1 covers core operations. P2 covers supporting capabilities. P3 covers optional enhancements.

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| BEAC-FEAT-701 | bc-01 Study releases | Study information draft | [OBSERVED] | Study author | P1 | [BEAC-FEAT-701](features/bc-01-study-releases.md) |
| BEAC-FEAT-702 | bc-01 Study releases | Eligibility definition | [OBSERVED] | Study author | P0 | [BEAC-FEAT-702](features/bc-01-study-releases.md) |
| BEAC-FEAT-703 | bc-01 Study releases | Consent definition | [OBSERVED] | Study author | P0 | [BEAC-FEAT-703](features/bc-01-study-releases.md) |
| BEAC-FEAT-704 | bc-01 Study releases | Questionnaire definition | [OBSERVED] | Study author | P0 | [BEAC-FEAT-704](features/bc-01-study-releases.md) |
| BEAC-FEAT-705 | bc-01 Study releases | Schedule definition | [OBSERVED] | Study author | P1 | [BEAC-FEAT-705](features/bc-01-study-releases.md) |
| BEAC-FEAT-706 | bc-01 Study releases | Study resources | [OBSERVED] | Study author | P2 | [BEAC-FEAT-706](features/bc-01-study-releases.md) |
| BEAC-FEAT-707 | bc-01 Study releases | Study publication | [OBSERVED] | Study publisher | P0 | [BEAC-FEAT-707](features/bc-01-study-releases.md) |
| BEAC-FEAT-708 | bc-01 Study releases | Published study entry | [OBSERVED] | Visitor | P1 | [BEAC-FEAT-708](features/bc-01-study-releases.md) |
| BEAC-FEAT-709 | bc-02 Enrollment | Recruitment sites | [OBSERVED] | Enrollment administrator | P1 | [BEAC-FEAT-709](features/bc-02-enrollment.md) |
| BEAC-FEAT-710 | bc-02 Enrollment | Scoped roster report | [OBSERVED] | Enrollment staff | P0 | [BEAC-FEAT-710](features/bc-02-enrollment.md) |
| BEAC-FEAT-711 | bc-02 Enrollment | Roster import | [OBSERVED] | Enrollment staff | P1 | [BEAC-FEAT-711](features/bc-02-enrollment.md) |
| BEAC-FEAT-712 | bc-02 Enrollment | Versioned eligibility screening | [OBSERVED] | Candidate | P0 | [BEAC-FEAT-712](features/bc-02-enrollment.md) |
| BEAC-FEAT-713 | bc-02 Enrollment | Eligibility outcome | [OBSERVED] | Candidate | P0 | [BEAC-FEAT-713](features/bc-02-enrollment.md) |
| BEAC-FEAT-714 | bc-02 Enrollment | Invitation validation | [OBSERVED] | Candidate | P0 | [BEAC-FEAT-714](features/bc-02-enrollment.md) |
| BEAC-FEAT-715 | bc-02 Enrollment | Account registration binding | [OBSERVED] | Candidate | P1 | [BEAC-FEAT-715](features/bc-02-enrollment.md) |
| BEAC-FEAT-716 | bc-02 Enrollment | Membership confirmation | [OBSERVED] | Candidate | P0 | [BEAC-FEAT-716](features/bc-02-enrollment.md) |
| BEAC-FEAT-717 | bc-02 Enrollment | Account verification binding | [OBSERVED] | Participant | P0 | [BEAC-FEAT-717](features/bc-02-enrollment.md) |
| BEAC-FEAT-718 | bc-02 Enrollment | Account recovery binding | [OBSERVED] | Participant | P0 | [BEAC-FEAT-718](features/bc-02-enrollment.md) |
| BEAC-FEAT-719 | bc-02 Enrollment | Study-bound session | [INFERRED: Medium] | Participant | P0 | [BEAC-FEAT-719](features/bc-02-enrollment.md) |
| BEAC-FEAT-720 | bc-02 Enrollment | Withdrawal recording | [OBSERVED] | Participant or delegated staff | P0 | [BEAC-FEAT-720](features/bc-02-enrollment.md) |
| BEAC-FEAT-721 | bc-02 Enrollment | Withdrawal guidance | [OBSERVED] | Participant | P1 | [BEAC-FEAT-721](features/bc-02-enrollment.md) |
| BEAC-FEAT-722 | bc-02 Enrollment | Withdrawal propagation | [OBSERVED] | Response custodian | P0 | [BEAC-FEAT-722](features/bc-02-enrollment.md) |
| BEAC-FEAT-723 | bc-03 Consent | Applicable consent presentation | [OBSERVED] | Candidate or participant | P0 | [BEAC-FEAT-723](features/bc-03-consent.md) |
| BEAC-FEAT-724 | bc-03 Consent | Consent decision recording | [OBSERVED] | Candidate or participant | P0 | [BEAC-FEAT-724](features/bc-03-consent.md) |
| BEAC-FEAT-725 | bc-03 Consent | Participant consent copy | [INFERRED: Medium] | Participant | P0 | [BEAC-FEAT-725](features/bc-03-consent.md) |
| BEAC-FEAT-726 | bc-03 Consent | Consent amendment indication | [OBSERVED] | Participant | P0 | [BEAC-FEAT-726](features/bc-03-consent.md) |
| BEAC-FEAT-727 | bc-03 Consent | Scoped consent history | [OBSERVED] | Consent reviewer | P0 | [BEAC-FEAT-727](features/bc-03-consent.md) |
| BEAC-FEAT-728 | bc-04 Assignments | Assignment availability | [OBSERVED] | Participant | P1 | [BEAC-FEAT-728](features/bc-04-assignments.md) |
| BEAC-FEAT-729 | bc-04 Assignments | Reference-based recurring assignments | [INFERRED: Medium] | Participant | P1 | [BEAC-FEAT-729](features/bc-04-assignments.md) |
| BEAC-FEAT-730 | bc-04 Assignments | Service-backed assignments | [OBSERVED] | Participant | P1 | [BEAC-FEAT-730](features/bc-04-assignments.md) |
| BEAC-FEAT-731 | bc-04 Assignments | Calendar window visibility | [OBSERVED] | Participant | P1 | [BEAC-FEAT-731](features/bc-04-assignments.md) |
| BEAC-FEAT-732 | bc-04 Assignments | Triggered and on-demand work | [OBSERVED] | Participant | P1 | [BEAC-FEAT-732](features/bc-04-assignments.md) |
| BEAC-FEAT-733 | bc-04 Assignments | Offset change reconciliation | [INFERRED: Medium] | Participant | P1 | [BEAC-FEAT-733](features/bc-04-assignments.md) |
| BEAC-FEAT-734 | bc-04 Assignments | Scoped cached schedule | [OBSERVED] | Participant | P1 | [BEAC-FEAT-734](features/bc-04-assignments.md) |
| BEAC-FEAT-735 | bc-04 Assignments | Missed occurrence | [OBSERVED] | Participant | P1 | [BEAC-FEAT-735](features/bc-04-assignments.md) |
| BEAC-FEAT-736 | bc-05 Capture and reporting | Assigned questionnaire selection | [OBSERVED] | Participant | P0 | [BEAC-FEAT-736](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-737 | bc-05 Capture and reporting | Resume saved work | [OBSERVED] | Participant | P1 | [BEAC-FEAT-737](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-738 | bc-05 Capture and reporting | Answer validation during capture | [OBSERVED] | Participant | P0 | [BEAC-FEAT-738](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-739 | bc-05 Capture and reporting | Local completion status | [OBSERVED] | Participant | P1 | [BEAC-FEAT-739](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-740 | bc-05 Capture and reporting | Study response attribution | [OBSERVED] | Participant | P0 | [BEAC-FEAT-740](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-741 | bc-05 Capture and reporting | Response submission | [OBSERVED] | Participant | P0 | [BEAC-FEAT-741](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-742 | bc-05 Capture and reporting | Timed response handoff | [OBSERVED] | Participant and response custodian | P0 | [BEAC-FEAT-742](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-743 | bc-05 Capture and reporting | Queued delivery retry | [OBSERVED] | Participant | P0 | [BEAC-FEAT-743](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-744 | bc-05 Capture and reporting | Durable receipt status | [RECOMMENDED STANDARD] | Participant | P0 | [BEAC-FEAT-744](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-745 | bc-05 Capture and reporting | Submission replay | [RECOMMENDED STANDARD] | Participant and response custodian | P0 | [BEAC-FEAT-745](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-746 | bc-05 Capture and reporting | Recorded progress report | [OBSERVED] | Participant | P0 | [BEAC-FEAT-746](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-747 | bc-05 Capture and reporting | Scoped answer retrieval | [INFERRED: Medium] | Response recipient | P0 | [BEAC-FEAT-747](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-748 | bc-05 Capture and reporting | Recruitment and answer separation | [INFERRED: Medium] | Response recipient | P0 | [BEAC-FEAT-748](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-749 | bc-05 Capture and reporting | Study-scoped response reference | [OBSERVED] | Participant | P0 | [BEAC-FEAT-749](features/bc-05-capture-and-reporting.md) |
| BEAC-FEAT-750 | bc-06 Communications | Scheduled invitation dispatch | [INFERRED: Medium] | Enrollment staff and scheduler | P1 | [BEAC-FEAT-750](features/bc-06-communications.md) |
| BEAC-FEAT-751 | bc-06 Communications | Invitation resend | [OBSERVED] | Enrollment staff | P2 | [BEAC-FEAT-751](features/bc-06-communications.md) |
| BEAC-FEAT-752 | bc-06 Communications | Study announcements | [INFERRED: Medium] | Study staff | P2 | [BEAC-FEAT-752](features/bc-06-communications.md) |
| BEAC-FEAT-753 | bc-06 Communications | Assignment reminder | [OBSERVED] | Participant and scheduler | P2 | [BEAC-FEAT-753](features/bc-06-communications.md) |
| BEAC-FEAT-754 | bc-06 Communications | Reminder authority selection | [OBSERVED] | Scheduler | P2 | [BEAC-FEAT-754](features/bc-06-communications.md) |
| BEAC-FEAT-755 | bc-07 Participant views | Delegated connection and status | [OBSERVED] | Participant | P0 | [BEAC-FEAT-755](features/bc-07-participant-views.md) |
| BEAC-FEAT-756 | bc-07 Participant views | Configured participant views | [INFERRED: Low] | Participant and study configuration owner | P2 | [BEAC-FEAT-756](features/bc-07-participant-views.md) |
