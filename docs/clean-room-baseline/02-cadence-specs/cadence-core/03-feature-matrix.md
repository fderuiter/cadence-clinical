# Feature matrix

| Feature ID | Bounded context | Capability | Origin | Actor | Criticality | Specification |
| --- | --- | --- | --- | --- | --- | --- |
| CORE-FEAT-701 | bc-01 | Register a study | [OBSERVED] | Study author | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-701-register-a-study) |
| CORE-FEAT-702 | bc-01 | Resolve a study revision | [OBSERVED] | Study reviewer | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-702-resolve-a-study-revision) |
| CORE-FEAT-703 | bc-01 | Amend a study definition | [OBSERVED] | Study author | P0 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-703-amend-a-study-definition) |
| CORE-FEAT-704 | bc-01 | Replay a study submission | [RECOMMENDED STANDARD] | Study author | P0 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-704-replay-a-study-submission) |
| CORE-FEAT-705 | bc-01 | Migrate a definition | [OBSERVED] | Study steward | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-705-migrate-a-definition) |
| CORE-FEAT-706 | bc-01 | Withdraw a study | [RECOMMENDED STANDARD] | Records custodian | P0 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-706-withdraw-a-study) |
| CORE-FEAT-707 | bc-01 | Discover study definitions | [OBSERVED] | Study reviewer | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-707-discover-study-definitions) |
| CORE-FEAT-708 | bc-01 | Compare study revisions | [OBSERVED] | Study reviewer | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-708-compare-study-revisions) |
| CORE-FEAT-709 | bc-01 | Project study content | [OBSERVED] | Study reviewer | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-709-project-study-content) |
| CORE-FEAT-710 | bc-01 | Preserve schedule relationships | [OBSERVED] | Study designer | P1 | [Specification](features/bc-01-study-definition-and-review.md#core-feat-710-preserve-schedule-relationships) |
| CORE-FEAT-711 | bc-02 | Advertise supported profiles | [OBSERVED] | Exchange client | P1 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-711-advertise-supported-profiles) |
| CORE-FEAT-712 | bc-02 | Run standalone study validation | [OBSERVED] | Study author | P1 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-712-run-standalone-study-validation) |
| CORE-FEAT-713 | bc-02 | Gate study writes on conformance | [OBSERVED] | Study author | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-713-gate-study-writes-on-conformance) |
| CORE-FEAT-714 | bc-02 | Bind conformance evidence to context | [OBSERVED] | Conformance operator | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-714-bind-conformance-evidence-to-context) |
| CORE-FEAT-715 | bc-02 | Expand a value set | [OBSERVED] | Clinical client | P1 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-715-expand-a-value-set) |
| CORE-FEAT-716 | bc-02 | Validate a coding | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-716-validate-a-coding) |
| CORE-FEAT-717 | bc-02 | Look up a code | [OBSERVED] | Clinical client | P1 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-717-look-up-a-code) |
| CORE-FEAT-718 | bc-02 | Translate a coding | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-718-translate-a-coding) |
| CORE-FEAT-719 | bc-02 | Import terminology | [OBSERVED] | Terminology administrator | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-719-import-terminology) |
| CORE-FEAT-720 | bc-03 | Create a clinical resource | [OBSERVED] | Clinical client | P1 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-720-create-a-clinical-resource) |
| CORE-FEAT-721 | bc-03 | Read a clinical resource | [OBSERVED] | Clinical client | P1 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-721-read-a-clinical-resource) |
| CORE-FEAT-722 | bc-03 | Update a clinical resource | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-722-update-a-clinical-resource) |
| CORE-FEAT-723 | bc-03 | Delete a clinical resource | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-723-delete-a-clinical-resource) |
| CORE-FEAT-724 | bc-03 | List retained versions | [OBSERVED] | Clinical reviewer | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-724-list-retained-versions) |
| CORE-FEAT-725 | bc-03 | Search clinical resources | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-725-search-clinical-resources) |
| CORE-FEAT-726 | bc-03 | Expand clinical search results | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-726-expand-clinical-search-results) |
| CORE-FEAT-727 | bc-03 | Page clinical search results | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-03-clinical-records-and-discovery.md#core-feat-727-page-clinical-search-results) |
| CORE-FEAT-728 | bc-04 | Authorize an operation | [RECOMMENDED STANDARD] | Human or service principal | P0 | [Specification](features/bc-04-access-bindings.md#core-feat-728-authorize-an-operation) |
| CORE-FEAT-729 | bc-04 | Evaluate cross-tenant delegation | [OBSERVED] | Tenant administrator | P0 | [Specification](features/bc-04-access-bindings.md#core-feat-729-evaluate-cross-tenant-delegation) |
| CORE-FEAT-730 | bc-04 | Project authorized fields | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-04-access-bindings.md#core-feat-730-project-authorized-fields) |
| CORE-FEAT-731 | bc-04 | Bind delegated clinical context | [OBSERVED] | Delegated application | P0 | [Specification](features/bc-04-access-bindings.md#core-feat-731-bind-delegated-clinical-context) |
| CORE-FEAT-732 | bc-05 | Process independent bundle entries | [OBSERVED] | Clinical integration | P1 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-732-process-independent-bundle-entries) |
| CORE-FEAT-733 | bc-05 | Commit a transaction bundle | [OBSERVED] | Clinical integration | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-733-commit-a-transaction-bundle) |
| CORE-FEAT-734 | bc-05 | Report deferred batch outcomes | [OBSERVED] | Clinical integration | P1 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-734-report-deferred-batch-outcomes) |
| CORE-FEAT-735 | bc-05 | Select an export population | [OBSERVED] | Export client | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-735-select-an-export-population) |
| CORE-FEAT-736 | bc-05 | Publish export results | [OBSERVED] | Export client | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-736-publish-export-results) |
| CORE-FEAT-737 | bc-05 | Cancel an export | [OBSERVED] | Export client | P1 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-737-cancel-an-export) |
| CORE-FEAT-738 | bc-05 | Store versioned binary content | [OBSERVED] | Clinical client | P1 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-738-store-versioned-binary-content) |
| CORE-FEAT-739 | bc-05 | Resolve a clinical attachment | [RECOMMENDED STANDARD] | Clinical client | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-739-resolve-a-clinical-attachment) |
| CORE-FEAT-740 | bc-05 | Issue a limited content link | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-740-issue-a-limited-content-link) |
| CORE-FEAT-741 | bc-05 | Report a content scan | [OBSERVED] | Attachment operator | P0 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-741-report-a-content-scan) |
| CORE-FEAT-742 | bc-06 | Record attributable change evidence | [RECOMMENDED STANDARD] | Authorized writer | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-742-record-attributable-change-evidence) |
| CORE-FEAT-743 | bc-06 | Retrieve activity and change evidence | [RECOMMENDED STANDARD] | Auditor | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-743-retrieve-activity-and-change-evidence) |
| CORE-FEAT-744 | bc-06 | Identify the target of clinical provenance | [OBSERVED] | Clinical client | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-744-identify-the-target-of-clinical-provenance) |
| CORE-FEAT-745 | bc-06 | Expose applicable signature evidence | [RECOMMENDED STANDARD] | Records custodian | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-745-expose-applicable-signature-evidence) |
| CORE-FEAT-746 | bc-06 | Match committed notification events | [OBSERVED] | Subscription operator | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-746-match-committed-notification-events) |
| CORE-FEAT-747 | bc-06 | Dispatch subscribed events | [OBSERVED] | Delivery operator | P1 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-747-dispatch-subscribed-events) |
| CORE-FEAT-748 | bc-06 | Resend a retained event version | [OBSERVED] | Delivery operator | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-748-resend-a-retained-event-version) |
| CORE-FEAT-749 | bc-07 | Report capability readiness | [RECOMMENDED STANDARD] | Runtime operator | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-749-report-capability-readiness) |
| CORE-FEAT-750 | bc-07 | Admit only ready operations | [RECOMMENDED STANDARD] | Traffic controller | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-750-admit-only-ready-operations) |
| CORE-FEAT-751 | bc-07 | Activate controlled configuration | [RECOMMENDED STANDARD] | Deployment operator | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-751-activate-controlled-configuration) |
| CORE-FEAT-752 | bc-07 | Preserve durable state | [OBSERVED] | Runtime operator | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-752-preserve-durable-state) |
| CORE-FEAT-753 | bc-07 | Capture a recoverable backup | [RECOMMENDED STANDARD] | Recovery operator | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-753-capture-a-recoverable-backup) |
| CORE-FEAT-754 | bc-07 | Reconcile a recovery candidate | [RECOMMENDED STANDARD] | Recovery operator | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-754-reconcile-a-recovery-candidate) |
| CORE-FEAT-755 | bc-07 | Activate a verified recovery | [RECOMMENDED STANDARD] | Recovery approver | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-755-activate-a-verified-recovery) |
| CORE-FEAT-756 | bc-07 | Promote an identified release | [RECOMMENDED STANDARD] | Release approver | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-756-promote-an-identified-release) |
| CORE-FEAT-757 | bc-07 | Control version overlap | [RECOMMENDED STANDARD] | Release controller | P0 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-757-control-version-overlap) |
| CORE-FEAT-758 | bc-07 | Report operational evidence | [RECOMMENDED STANDARD] | Operations reviewer | P1 | [Specification](features/bc-07-runtime-and-recovery.md#core-feat-758-report-operational-evidence) |
| CORE-FEAT-759 | bc-02 | Assess clinical representation conformance | [OBSERVED] | Conformance reviewer | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-759-assess-clinical-representation-conformance) |
| CORE-FEAT-760 | bc-02 | Select effective clinical profiles | [OBSERVED] | Conformance reviewer | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-760-select-effective-clinical-profiles) |
| CORE-FEAT-761 | bc-02 | Gate clinical writes on conformance | [RECOMMENDED STANDARD] | Clinical client | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-761-gate-clinical-writes-on-conformance) |
| CORE-FEAT-762 | bc-02 | Compare matching clinical assessments | [RECOMMENDED STANDARD] | Conformance reviewer | P1 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-762-compare-matching-clinical-assessments) |
| CORE-FEAT-763 | bc-02 | Qualify clinical release conversion | [OBSERVED] | Exchange client | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-763-qualify-clinical-release-conversion) |
| CORE-FEAT-764 | bc-02 | Disclose clinical conversion loss | [RECOMMENDED STANDARD] | Exchange client | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-764-disclose-clinical-conversion-loss) |
| CORE-FEAT-765 | bc-02 | Assess terminology bindings | [OBSERVED] | Conformance reviewer | P0 | [Specification](features/bc-02-conformance-and-terminology.md#core-feat-765-assess-terminology-bindings) |
| CORE-FEAT-766 | bc-08 | Search terminology concepts | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-766-search-terminology-concepts) |
| CORE-FEAT-767 | bc-08 | Inspect concept relationships | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-767-inspect-concept-relationships) |
| CORE-FEAT-768 | bc-08 | Resolve retired concepts | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-768-resolve-retired-concepts) |
| CORE-FEAT-769 | bc-08 | Resolve a data element version | [OBSERVED] | Registry consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-769-resolve-a-data-element-version) |
| CORE-FEAT-770 | bc-08 | Disambiguate registry questions | [OBSERVED] | Registry consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-770-disambiguate-registry-questions) |
| CORE-FEAT-771 | bc-08 | Retrieve permissible value evidence | [OBSERVED] | Registry consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-771-retrieve-permissible-value-evidence) |
| CORE-FEAT-772 | bc-08 | Resolve cross-reference evidence | [OBSERVED] | Registry consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-772-resolve-cross-reference-evidence) |
| CORE-FEAT-773 | bc-08 | Identify effective reference releases | [OBSERVED] | Terminology consumer | P0 | [Specification](features/bc-08-semantic-reference.md#core-feat-773-identify-effective-reference-releases) |
| CORE-FEAT-774 | bc-08 | Attribute reference results | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-08-semantic-reference.md#core-feat-774-attribute-reference-results) |
| CORE-FEAT-775 | bc-09 | Discover vocabulary availability | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-09-terminology-distribution.md#core-feat-775-discover-vocabulary-availability) |
| CORE-FEAT-776 | bc-09 | Bind terminology distribution requests | [OBSERVED] | Terminology consumer | P0 | [Specification](features/bc-09-terminology-distribution.md#core-feat-776-bind-terminology-distribution-requests) |
| CORE-FEAT-777 | bc-09 | Request a vocabulary entitlement | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-09-terminology-distribution.md#core-feat-777-request-a-vocabulary-entitlement) |
| CORE-FEAT-778 | bc-09 | Apply a vocabulary entitlement decision | [OBSERVED] | Vocabulary steward | P0 | [Specification](features/bc-09-terminology-distribution.md#core-feat-778-apply-a-vocabulary-entitlement-decision) |
| CORE-FEAT-779 | bc-09 | Report terminology preparation status | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-09-terminology-distribution.md#core-feat-779-report-terminology-preparation-status) |
| CORE-FEAT-780 | bc-09 | Retrieve a terminology package | [OBSERVED] | Terminology consumer | P0 | [Specification](features/bc-09-terminology-distribution.md#core-feat-780-retrieve-a-terminology-package) |
| CORE-FEAT-781 | bc-09 | Regenerate unavailable terminology artifacts | [OBSERVED] | Terminology consumer | P1 | [Specification](features/bc-09-terminology-distribution.md#core-feat-781-regenerate-unavailable-terminology-artifacts) |
| CORE-FEAT-782 | bc-09 | Apply vocabulary release preferences | [OBSERVED] | Terminology consumer | P2 | [Specification](features/bc-09-terminology-distribution.md#core-feat-782-apply-vocabulary-release-preferences) |
| CORE-FEAT-783 | bc-06 | Validate subscription activation | [OBSERVED] | Subscription operator | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-783-validate-subscription-activation) |
| CORE-FEAT-784 | bc-05 | Expose deferred export disposition | [OBSERVED] | Export client | P1 | [Specification](features/bc-05-clinical-exchange-and-content.md#core-feat-784-expose-deferred-export-disposition) |
| CORE-FEAT-785 | bc-06 | Record attributable consent decisions | [OBSERVED] | Clinical governance reviewer | P0 | [Specification](features/bc-06-evidence-and-delivery-bindings.md#core-feat-785-record-attributable-consent-decisions) |
