# Feature matrix

P0 covers integrity, safety or compliance. P1 covers core operations. P2 covers supporting operations. P3 covers optional capabilities.

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| LENS-FEAT-701 | bc-01 Imaging intake | Receive imaging objects | [OBSERVED] | Intake operator or admitted modality | P1 | [LENS-FEAT-701](features/bc-01-imaging-intake.md) |
| LENS-FEAT-702 | bc-01 Imaging intake | Maintain imaging hierarchy | [OBSERVED] | Intake operator or admitted modality | P1 | [LENS-FEAT-702](features/bc-01-imaging-intake.md) |
| LENS-FEAT-703 | bc-01 Imaging intake | Resolve staged routing | [OBSERVED] | Intake operator or admitted modality | P1 | [LENS-FEAT-703](features/bc-01-imaging-intake.md) |
| LENS-FEAT-704 | bc-01 Imaging intake | Resolve duplicate content | [INFERRED: High] | Intake operator or admitted modality | P0 | [LENS-FEAT-704](features/bc-01-imaging-intake.md) |
| LENS-FEAT-705 | bc-01 Imaging intake | Commit an imaging candidate | [OBSERVED] | Intake operator or admitted modality | P1 | [LENS-FEAT-705](features/bc-01-imaging-intake.md) |
| LENS-FEAT-706 | bc-01 Imaging intake | Reconcile package intake | [OBSERVED] | Intake operator or admitted modality | P0 | [LENS-FEAT-706](features/bc-01-imaging-intake.md) |
| LENS-FEAT-707 | bc-01 Imaging intake | Maintain imaging metadata | [OBSERVED] | Intake operator or admitted modality | P1 | [LENS-FEAT-707](features/bc-01-imaging-intake.md) |
| LENS-FEAT-708 | bc-01 Imaging intake | Verify imaging confidentiality | [RECOMMENDED STANDARD] | Intake operator or admitted modality | P0 | [LENS-FEAT-708](features/bc-01-imaging-intake.md) |
| LENS-FEAT-709 | bc-01 Imaging intake | Preserve imaging holds | [RECOMMENDED STANDARD] | Intake operator or admitted modality | P0 | [LENS-FEAT-709](features/bc-01-imaging-intake.md) |
| LENS-FEAT-710 | bc-02 Imaging discovery and review | Search and open imaging studies | [OBSERVED] | Imaging reviewer | P1 | [LENS-FEAT-710](features/bc-02-imaging-review.md) |
| LENS-FEAT-711 | bc-02 Imaging discovery and review | Retrieve an addressed image | [OBSERVED] | Imaging reviewer | P1 | [LENS-FEAT-711](features/bc-02-imaging-review.md) |
| LENS-FEAT-712 | bc-02 Imaging discovery and review | Report series availability | [RECOMMENDED STANDARD] | Imaging reviewer | P1 | [LENS-FEAT-712](features/bc-02-imaging-review.md) |
| LENS-FEAT-713 | bc-02 Imaging discovery and review | Control image presentation | [OBSERVED] | Imaging reviewer | P2 | [LENS-FEAT-713](features/bc-02-imaging-review.md) |
| LENS-FEAT-714 | bc-02 Imaging discovery and review | Maintain working measurements | [OBSERVED] | Imaging reviewer | P1 | [LENS-FEAT-714](features/bc-02-imaging-review.md) |
| LENS-FEAT-715 | bc-02 Imaging discovery and review | Record measurement calibration | [RECOMMENDED STANDARD] | Imaging reviewer | P0 | [LENS-FEAT-715](features/bc-02-imaging-review.md) |
| LENS-FEAT-716 | bc-02 Imaging discovery and review | Exchange imaging review outputs | [OBSERVED] | Imaging reviewer | P1 | [LENS-FEAT-716](features/bc-02-imaging-review.md) |
| LENS-FEAT-717 | bc-02 Imaging discovery and review | Reopen an imaging report | [OBSERVED] | Imaging reviewer | P1 | [LENS-FEAT-717](features/bc-02-imaging-review.md) |
| LENS-FEAT-718 | bc-02 Imaging discovery and review | Mediated imaging sharing | [INFERRED: High] | Imaging reviewer | P1 | [LENS-FEAT-718](features/bc-02-imaging-review.md) |
| LENS-FEAT-719 | bc-03 Imaging transfer | Select native retrieval route | [OBSERVED] | Integration operator or admitted peer | P1 | [LENS-FEAT-719](features/bc-03-imaging-transfer.md) |
| LENS-FEAT-720 | bc-03 Imaging transfer | Verify selected archive delivery | [RECOMMENDED STANDARD] | Integration operator or admitted peer | P1 | [LENS-FEAT-720](features/bc-03-imaging-transfer.md) |
| LENS-FEAT-721 | bc-03 Imaging transfer | Operate imaging transfers | [OBSERVED] | Integration operator or admitted peer | P1 | [LENS-FEAT-721](features/bc-03-imaging-transfer.md) |
| LENS-FEAT-722 | bc-04 Laboratory intake and bench work | Register scoped orders | [OBSERVED] | Intake or bench worker | P0 | [LENS-FEAT-722](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-723 | bc-04 Laboratory intake and bench work | Correlate electronic orders | [OBSERVED] | Intake or bench worker | P1 | [LENS-FEAT-723](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-724 | bc-04 Laboratory intake and bench work | Produce specimen labels | [OBSERVED] | Intake or bench worker | P1 | [LENS-FEAT-724](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-725 | bc-04 Laboratory intake and bench work | Record specimen custody | [OBSERVED] | Intake or bench worker | P0 | [LENS-FEAT-725](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-726 | bc-04 Laboratory intake and bench work | Record specimen disposition | [OBSERVED] | Intake or bench worker | P0 | [LENS-FEAT-726](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-727 | bc-04 Laboratory intake and bench work | Assign laboratory work | [OBSERVED] | Intake or bench worker | P0 | [LENS-FEAT-727](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-728 | bc-04 Laboratory intake and bench work | Configure laboratory definitions | [OBSERVED] | Intake or bench worker | P1 | [LENS-FEAT-728](features/bc-04-laboratory-intake.md) |
| LENS-FEAT-729 | bc-05 Laboratory results and publication | Capture laboratory results | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P0 | [LENS-FEAT-729](features/bc-05-laboratory-results.md) |
| LENS-FEAT-730 | bc-05 Laboratory results and publication | Evaluate result context | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P1 | [LENS-FEAT-730](features/bc-05-laboratory-results.md) |
| LENS-FEAT-731 | bc-05 Laboratory results and publication | Submit or return result work | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P1 | [LENS-FEAT-731](features/bc-05-laboratory-results.md) |
| LENS-FEAT-732 | bc-05 Laboratory results and publication | Enforce review policy | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P0 | [LENS-FEAT-732](features/bc-05-laboratory-results.md) |
| LENS-FEAT-733 | bc-05 Laboratory results and publication | Separate result approval from publication | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P0 | [LENS-FEAT-733](features/bc-05-laboratory-results.md) |
| LENS-FEAT-734 | bc-05 Laboratory results and publication | Bind release signatures | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P0 | [LENS-FEAT-734](features/bc-05-laboratory-results.md) |
| LENS-FEAT-735 | bc-05 Laboratory results and publication | Issue laboratory reports | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P1 | [LENS-FEAT-735](features/bc-05-laboratory-results.md) |
| LENS-FEAT-736 | bc-05 Laboratory results and publication | Publish a laboratory correction | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P0 | [LENS-FEAT-736](features/bc-05-laboratory-results.md) |
| LENS-FEAT-737 | bc-05 Laboratory results and publication | Track report dispatch | [OBSERVED] | Bench worker, reviewer, supervisor or authorized recipient | P1 | [LENS-FEAT-737](features/bc-05-laboratory-results.md) |
| LENS-FEAT-738 | bc-06 Laboratory exchange | Read scoped laboratory records | [OBSERVED] | Authorized partner or integration operator | P0 | [LENS-FEAT-738](features/bc-06-laboratory-exchange.md) |
| LENS-FEAT-739 | bc-06 Laboratory exchange | Map laboratory exchange content | [OBSERVED] | Authorized partner or integration operator | P1 | [LENS-FEAT-739](features/bc-06-laboratory-exchange.md) |
| LENS-FEAT-740 | bc-06 Laboratory exchange | Evaluate exchange acknowledgements | [OBSERVED] | Authorized partner or integration operator | P0 | [LENS-FEAT-740](features/bc-06-laboratory-exchange.md) |
| LENS-FEAT-741 | bc-06 Laboratory exchange | Replay selected laboratory exchange | [OBSERVED] | Authorized partner or integration operator | P1 | [LENS-FEAT-741](features/bc-06-laboratory-exchange.md) |
| LENS-FEAT-742 | bc-07 Telemetry capture and delivery | Bind telemetry to enrollment | [OBSERVED] | Participant or authorized source | P1 | [LENS-FEAT-742](features/bc-07-telemetry-capture.md) |
| LENS-FEAT-743 | bc-07 Telemetry capture and delivery | Preserve telemetry source identity | [OBSERVED] | Participant or authorized source | P0 | [LENS-FEAT-743](features/bc-07-telemetry-capture.md) |
| LENS-FEAT-744 | bc-07 Telemetry capture and delivery | Send pending telemetry | [OBSERVED] | Participant or authorized source | P1 | [LENS-FEAT-744](features/bc-07-telemetry-capture.md) |
| LENS-FEAT-745 | bc-07 Telemetry capture and delivery | Expose reported telemetry delivery | [OBSERVED] | Participant or authorized source | P1 | [LENS-FEAT-745](features/bc-07-telemetry-capture.md) |
| LENS-FEAT-746 | bc-08 Telemetry intake and export | Retrieve scoped telemetry batches | [OBSERVED] | Integration operator or data steward | P0 | [LENS-FEAT-746](features/bc-08-telemetry-processing.md) |
| LENS-FEAT-747 | bc-08 Telemetry intake and export | Normalize telemetry observations | [OBSERVED] | Integration operator or data steward | P1 | [LENS-FEAT-747](features/bc-08-telemetry-processing.md) |
| LENS-FEAT-748 | bc-08 Telemetry intake and export | Select time-bounded observations | [OBSERVED] | Integration operator or data steward | P1 | [LENS-FEAT-748](features/bc-08-telemetry-processing.md) |
| LENS-FEAT-749 | bc-08 Telemetry intake and export | Publish telemetry datasets | [OBSERVED] | Integration operator or data steward | P1 | [LENS-FEAT-749](features/bc-08-telemetry-processing.md) |
| LENS-FEAT-750 | bc-09 Record governance | Enforce protected scope | [OBSERVED] | Scope administrator, auditor or authorized recipient | P0 | [LENS-FEAT-750](features/bc-09-record-governance.md) |
| LENS-FEAT-751 | bc-09 Record governance | Control privileged access | [OBSERVED] | Scope administrator, auditor or authorized recipient | P1 | [LENS-FEAT-751](features/bc-09-record-governance.md) |
| LENS-FEAT-752 | bc-09 Record governance | Reconstruct record custody | [OBSERVED] | Scope administrator, auditor or authorized recipient | P0 | [LENS-FEAT-752](features/bc-09-record-governance.md) |
| LENS-FEAT-753 | bc-09 Record governance | Track notification state | [OBSERVED] | Scope administrator, auditor or authorized recipient | P2 | [LENS-FEAT-753](features/bc-09-record-governance.md) |
| LENS-FEAT-754 | bc-09 Record governance | Activate event subscriptions | [OBSERVED] | Scope administrator, auditor or authorized recipient | P2 | [LENS-FEAT-754](features/bc-09-record-governance.md) |
| LENS-FEAT-755 | bc-09 Record governance | Reconcile repeated operations | [OBSERVED] | Scope administrator, auditor or authorized recipient | P0 | [LENS-FEAT-755](features/bc-09-record-governance.md) |
