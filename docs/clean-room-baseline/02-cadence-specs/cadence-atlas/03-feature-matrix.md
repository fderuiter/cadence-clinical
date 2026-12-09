# Feature matrix

P0 denotes safety, integrity, access or compliance. P1 denotes core operations. P2 denotes supporting capabilities.

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| ATLA-FEAT-701 | bc-01 Study operations | Register study | [OBSERVED] | Study administrator | P1 | [ATLA-FEAT-701](features/bc-01-study-operations.md) |
| ATLA-FEAT-702 | bc-01 Study operations | Change study state | [OBSERVED] | Study administrator | P1 | [ATLA-FEAT-702](features/bc-01-study-operations.md) |
| ATLA-FEAT-703 | bc-01 Study operations | Assign organizational ownership | [OBSERVED] | Study administrator | P1 | [ATLA-FEAT-703](features/bc-01-study-operations.md) |
| ATLA-FEAT-704 | bc-01 Study operations | Maintain study groups | [OBSERVED] | Study administrator | P1 | [ATLA-FEAT-704](features/bc-01-study-operations.md) |
| ATLA-FEAT-705 | bc-01 Study operations | Find studies | [OBSERVED] | Coordinator | P1 | [ATLA-FEAT-705](features/bc-01-study-operations.md) |
| ATLA-FEAT-706 | bc-01 Study operations | Assign study roles | [OBSERVED] | Study administrator | P0 | [ATLA-FEAT-706](features/bc-01-study-operations.md) |
| ATLA-FEAT-707 | bc-01 Study operations | Assign roster duty | [OBSERVED] | Roster coordinator | P1 | [ATLA-FEAT-707](features/bc-01-study-operations.md) |
| ATLA-FEAT-708 | bc-01 Study operations | Claim roster duty | [OBSERVED] | Staff member | P1 | [ATLA-FEAT-708](features/bc-01-study-operations.md) |
| ATLA-FEAT-709 | bc-01 Study operations | Inspect roster conflicts | [OBSERVED] | Roster coordinator | P1 | [ATLA-FEAT-709](features/bc-01-study-operations.md) |
| ATLA-FEAT-710 | bc-01 Study operations | Notify duty assignee | [OBSERVED] | Roster coordinator | P1 | [ATLA-FEAT-710](features/bc-01-study-operations.md) |
| ATLA-FEAT-711 | bc-02 Recruitment and visits | Find screening candidates | [OBSERVED] | Recruiter | P1 | [ATLA-FEAT-711](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-712 | bc-02 Recruitment and visits | Record screening answer | [OBSERVED] | Recruiter | P1 | [ATLA-FEAT-712](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-713 | bc-02 Recruitment and visits | Associate candidate with study | [OBSERVED] | Recruiter | P1 | [ATLA-FEAT-713](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-714 | bc-02 Recruitment and visits | Advance recruitment state | [OBSERVED] | Recruiter | P0 | [ATLA-FEAT-714](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-715 | bc-02 Recruitment and visits | Read recruitment history | [OBSERVED] | Monitor | P1 | [ATLA-FEAT-715](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-716 | bc-02 Recruitment and visits | Correct recruitment decision | [RECOMMENDED STANDARD] | Recruitment supervisor | P0 | [ATLA-FEAT-716](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-717 | bc-02 Recruitment and visits | Maintain visit definitions | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-717](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-718 | bc-02 Recruitment and visits | Validate fixed visit windows | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-718](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-719 | bc-02 Recruitment and visits | Resolve relative visit windows | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-719](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-720 | bc-02 Recruitment and visits | Inspect visit conflicts | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-720](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-721 | bc-02 Recruitment and visits | Revise visit schedule | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-721](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-722 | bc-02 Recruitment and visits | Export visit schedule | [OBSERVED] | Scheduler | P1 | [ATLA-FEAT-722](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-723 | bc-02 Recruitment and visits | Report recruitment totals | [OBSERVED] | Monitor | P1 | [ATLA-FEAT-723](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-724 | bc-02 Recruitment and visits | Export recruitment report | [OBSERVED] | Monitor | P1 | [ATLA-FEAT-724](features/bc-02-recruitment-and-visits.md) |
| ATLA-FEAT-725 | bc-03 Intake and filing | Accept document intake | [OBSERVED] | Contributor or intake identity | P1 | [ATLA-FEAT-725](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-726 | bc-03 Intake and filing | Report intake rejection | [OBSERVED] | Intake service | P1 | [ATLA-FEAT-726](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-727 | bc-03 Intake and filing | Retry deferred work | [OBSERVED] | Operations service | P1 | [ATLA-FEAT-727](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-728 | bc-03 Intake and filing | Find duplicate candidates | [OBSERVED] | Contributor | P2 | [ATLA-FEAT-728](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-729 | bc-03 Intake and filing | Classify a record | [OBSERVED] + [RECOMMENDED STANDARD] | Contributor or custodian | P1 | [ATLA-FEAT-729](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-730 | bc-03 Intake and filing | Validate filing attributes | [OBSERVED] + [RECOMMENDED STANDARD] | Contributor or custodian | P0 | [ATLA-FEAT-730](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-731 | bc-03 Intake and filing | Correct metadata | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-731](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-732 | bc-03 Intake and filing | Group records by label | [OBSERVED] | Custodian | P2 | [ATLA-FEAT-732](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-733 | bc-03 Intake and filing | Create folder | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-733](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-734 | bc-03 Intake and filing | Move or rename item | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-734](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-735 | bc-03 Intake and filing | Copy item | [INFERRED: Medium] | Contributor | P0 | [ATLA-FEAT-735](features/bc-03-intake-and-filing.md) |
| ATLA-FEAT-736 | bc-04 Version custody and review | Receive replacement content | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-736](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-737 | bc-04 Version custody and review | Assemble retained version | [OBSERVED] | Contributor | P0 | [ATLA-FEAT-737](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-738 | bc-04 Version custody and review | Save document content | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-738](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-739 | bc-04 Version custody and review | Publish current version | [OBSERVED] + [RECOMMENDED STANDARD] | Custodian | P0 | [ATLA-FEAT-739](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-740 | bc-04 Version custody and review | Read version history | [OBSERVED] | Reviewer | P1 | [ATLA-FEAT-740](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-741 | bc-04 Version custody and review | Retrieve original bytes | [OBSERVED] + [RECOMMENDED STANDARD] | Reviewer or inspector | P0 | [ATLA-FEAT-741](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-742 | bc-04 Version custody and review | Reserve editing | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-742](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-743 | bc-04 Version custody and review | Check in reserved content | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-743](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-744 | bc-04 Version custody and review | Cancel edit reservation | [OBSERVED] | Contributor | P1 | [ATLA-FEAT-744](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-745 | bc-04 Version custody and review | Restore historical version | [OBSERVED] | Custodian | P0 | [ATLA-FEAT-745](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-746 | bc-04 Version custody and review | Route version for review | [OBSERVED] + [RECOMMENDED STANDARD] | Contributor or review coordinator | P1 | [ATLA-FEAT-746](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-747 | bc-04 Version custody and review | Record review disposition | [OBSERVED] + [RECOMMENDED STANDARD] | Reviewer | P0 | [ATLA-FEAT-747](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-748 | bc-04 Version custody and review | Read review history | [OBSERVED] | Reviewer or custodian | P1 | [ATLA-FEAT-748](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-749 | bc-04 Version custody and review | Apply timed review transition | [OBSERVED] | Review service | P0 | [ATLA-FEAT-749](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-750 | bc-04 Version custody and review | Run configured review action | [OBSERVED] | Review service | P1 | [ATLA-FEAT-750](features/bc-04-version-custody-and-review.md) |
| ATLA-FEAT-751 | bc-05 Access and discovery | Evaluate scoped authority | [OBSERVED] + [RECOMMENDED STANDARD] | Authorized service | P0 | [ATLA-FEAT-751](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-752 | bc-05 Access and discovery | Inspect effective grants | [OBSERVED] | Security administrator | P2 | [ATLA-FEAT-752](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-753 | bc-05 Access and discovery | Update object grants | [OBSERVED] | Security administrator | P0 | [ATLA-FEAT-753](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-754 | bc-05 Access and discovery | Change inheritance | [OBSERVED] | Security administrator | P0 | [ATLA-FEAT-754](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-755 | bc-05 Access and discovery | Browse authorized hierarchy | [OBSERVED] | Reviewer | P1 | [ATLA-FEAT-755](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-756 | bc-05 Access and discovery | Search authorized documents | [OBSERVED] | Reviewer | P1 | [ATLA-FEAT-756](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-757 | bc-05 Access and discovery | Compute search totals | [OBSERVED] | Reviewer | P0 | [ATLA-FEAT-757](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-758 | bc-05 Access and discovery | Compute search facets | [OBSERVED] | Reviewer | P0 | [ATLA-FEAT-758](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-759 | bc-05 Access and discovery | Refresh discovery | [OBSERVED] | Search administrator or service | P1 | [ATLA-FEAT-759](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-760 | bc-05 Access and discovery | Mask protected assignments | [OBSERVED] | Monitor | P0 | [ATLA-FEAT-760](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-761 | bc-05 Access and discovery | Disclose one assignment | [OBSERVED] | Disclosure operator | P0 | [ATLA-FEAT-761](features/bc-05-access-and-discovery.md) |
| ATLA-FEAT-762 | bc-06 Evidence retention and exchange | Resolve filing expectations | [RECOMMENDED STANDARD] | Records custodian | P1 | [ATLA-FEAT-762](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-763 | bc-06 Evidence retention and exchange | Report filing completeness | [RECOMMENDED STANDARD] | Custodian or inspector | P1 | [ATLA-FEAT-763](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-764 | bc-06 Evidence retention and exchange | Withdraw from active custody | [OBSERVED] | Contributor or custodian | P0 | [ATLA-FEAT-764](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-765 | bc-06 Evidence retention and exchange | Recover withdrawn item | [OBSERVED] | Custodian | P0 | [ATLA-FEAT-765](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-766 | bc-06 Evidence retention and exchange | Dispose retained item | [OBSERVED] + [RECOMMENDED STANDARD] | Records custodian | P0 | [ATLA-FEAT-766](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-767 | bc-06 Evidence retention and exchange | Read scoped activity | [OBSERVED] | Monitor or custodian | P0 | [ATLA-FEAT-767](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-768 | bc-06 Evidence retention and exchange | Reconstruct custody | [INFERRED: Medium] | Records custodian | P0 | [ATLA-FEAT-768](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-769 | bc-06 Evidence retention and exchange | Configure optional activity | [OBSERVED] | Activity administrator | P0 | [ATLA-FEAT-769](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-770 | bc-06 Evidence retention and exchange | Inspect version signature evidence | [OBSERVED] + [RECOMMENDED STANDARD] | Authorized verifier | P0 | [ATLA-FEAT-770](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-771 | bc-06 Evidence retention and exchange | Generate rendition | [OBSERVED] | Reviewer or processing service | P2 | [ATLA-FEAT-771](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-772 | bc-06 Evidence retention and exchange | Retrieve rendition | [OBSERVED] | Reviewer or inspector | P0 | [ATLA-FEAT-772](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-773 | bc-06 Evidence retention and exchange | Request export bundle | [OBSERVED] | Custodian | P1 | [ATLA-FEAT-773](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-774 | bc-06 Evidence retention and exchange | Release controlled copy | [OBSERVED] + [RECOMMENDED STANDARD] | Custodian | P0 | [ATLA-FEAT-774](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-775 | bc-06 Evidence retention and exchange | Import version history | [OBSERVED] | Exchange administrator | P1 | [ATLA-FEAT-775](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-776 | bc-06 Evidence retention and exchange | Authorize inbound exchange | [INFERRED: Medium] | Exchange administrator | P0 | [ATLA-FEAT-776](features/bc-06-evidence-retention-and-exchange.md) |
| ATLA-FEAT-777 | bc-06 Evidence retention and exchange | Exchange repository content | [OBSERVED] | Exchange client | P1 | [ATLA-FEAT-777](features/bc-06-evidence-retention-and-exchange.md) |
