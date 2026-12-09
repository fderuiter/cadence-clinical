# Feature matrix

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| ALLO-FEAT-701 | bc-01 Study design | Define study sites | [OBSERVED] | Study administrator | P1 | [ALLO-FEAT-701](features/bc-01-study-design.md) |
| ALLO-FEAT-702 | bc-01 Study design | Configure arms | [OBSERVED] | Statistician | P0 | [ALLO-FEAT-702](features/bc-01-study-design.md) |
| ALLO-FEAT-703 | bc-01 Study design | Configure strata | [OBSERVED] | Statistician | P0 | [ALLO-FEAT-703](features/bc-01-study-design.md) |
| ALLO-FEAT-704 | bc-01 Study design | Validate allocation design | [OBSERVED] | Study administrator | P0 | [ALLO-FEAT-704](features/bc-01-study-design.md) |
| ALLO-FEAT-705 | bc-01 Study design | Initialize test enrollment | [OBSERVED] | Study administrator | P1 | [ALLO-FEAT-705](features/bc-01-study-design.md) |
| ALLO-FEAT-706 | bc-01 Study design | Activate live enrollment | [OBSERVED] | Study administrator | P0 | [ALLO-FEAT-706](features/bc-01-study-design.md) |
| ALLO-FEAT-707 | bc-01 Study design | Control enrollment lock | [OBSERVED] | Study administrator | P0 | [ALLO-FEAT-707](features/bc-01-study-design.md) |
| ALLO-FEAT-708 | bc-01 Study design | Manage study archival | [OBSERVED] | Study administrator | P0 | [ALLO-FEAT-708](features/bc-01-study-design.md) |
| ALLO-FEAT-709 | bc-01 Study design | Version design amendments | [RECOMMENDED STANDARD] | Trial design owner | P0 | [ALLO-FEAT-709](features/bc-01-study-design.md) |
| ALLO-FEAT-710 | bc-02 Enrollment and allocation | Validate enrollment context | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-710](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-711 | bc-02 Enrollment and allocation | Validate participant pseudonym | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-711](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-712 | bc-02 Enrollment and allocation | Resolve allocation stratum | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-712](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-713 | bc-02 Enrollment and allocation | Enforce capacity | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-713](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-714 | bc-02 Enrollment and allocation | Apply effective strategy | [RECOMMENDED STANDARD] | Statistician or allocation service | P0 | [ALLO-FEAT-714](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-715 | bc-02 Enrollment and allocation | Commit assignment | [OBSERVED] | Allocation service | P0 | [ALLO-FEAT-715](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-716 | bc-02 Enrollment and allocation | Resolve duplicate requests | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-716](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-717 | bc-02 Enrollment and allocation | Preserve concurrent admission limits | [INFERRED: High] | Allocation service | P0 | [ALLO-FEAT-717](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-718 | bc-02 Enrollment and allocation | Correct or release participant records | [OBSERVED] | Study or site operator | P0 | [ALLO-FEAT-718](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-719 | bc-02 Enrollment and allocation | Preserve decision covariates | [RECOMMENDED STANDARD] | Study or site operator | P0 | [ALLO-FEAT-719](features/bc-02-enrollment-allocation.md) |
| ALLO-FEAT-720 | bc-03 Access and concealment | Manage study grants | [OBSERVED] | Access administrator | P0 | [ALLO-FEAT-720](features/bc-03-access-concealment.md) |
| ALLO-FEAT-721 | bc-03 Access and concealment | Delegate site operations | [OBSERVED] | Access administrator | P0 | [ALLO-FEAT-721](features/bc-03-access-concealment.md) |
| ALLO-FEAT-722 | bc-03 Access and concealment | Enforce current operation authority | [OBSERVED] | All principals | P0 | [ALLO-FEAT-722](features/bc-03-access-concealment.md) |
| ALLO-FEAT-723 | bc-03 Access and concealment | Version authenticated integration | [OBSERVED] | Integration | P0 | [ALLO-FEAT-723](features/bc-03-access-concealment.md) |
| ALLO-FEAT-724 | bc-03 Access and concealment | Enforce allocation concealment | [RECOMMENDED STANDARD] | Sponsor blinding owner | P0 | [ALLO-FEAT-724](features/bc-03-access-concealment.md) |
| ALLO-FEAT-725 | bc-03 Access and concealment | Authorize emergency unblinding | [RECOMMENDED STANDARD] | Emergency clinician | P0 | [ALLO-FEAT-725](features/bc-03-access-concealment.md) |
| ALLO-FEAT-726 | bc-04 Oversight and retention | Retrieve an assignment | [OBSERVED] | Site staff or integration | P0 | [ALLO-FEAT-726](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-727 | bc-04 Oversight and retention | List participants | [OBSERVED] | Site staff or monitor | P1 | [ALLO-FEAT-727](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-728 | bc-04 Oversight and retention | Export scoped participant records | [OBSERVED] | Export reviewer | P0 | [ALLO-FEAT-728](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-729 | bc-04 Oversight and retention | Report scoped allocation statistics | [OBSERVED] | Monitor | P1 | [ALLO-FEAT-729](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-730 | bc-04 Oversight and retention | Retrieve scoped audit evidence | [OBSERVED] | Audit reviewer | P0 | [ALLO-FEAT-730](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-731 | bc-04 Oversight and retention | Reconstruct decision history | [RECOMMENDED STANDARD] | Records reviewer | P0 | [ALLO-FEAT-731](features/bc-04-oversight-retention.md) |
| ALLO-FEAT-732 | bc-04 Oversight and retention | Evaluate archive retention | [OBSERVED] | Records owner or scheduled service | P0 | [ALLO-FEAT-732](features/bc-04-oversight-retention.md) |
