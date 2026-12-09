# Feature matrix

Criticality reflects the impact of failure in the intended design workflow. Origin identifies the evidence for the capability. Each linked feature gives proposed acceptance scenarios.

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Spec file |
| --- | --- | --- | --- | --- | --- | --- |
| BLUE-FEAT-701 | bc-01 Study definition | Create study | [OBSERVED] | Designer | P1 | [BLUE-FEAT-701](features/bc-01-study-definition.md) |
| BLUE-FEAT-702 | bc-01 Study definition | Clone study | [OBSERVED] | Designer | P1 | [BLUE-FEAT-702](features/bc-01-study-definition.md) |
| BLUE-FEAT-703 | bc-01 Study definition | Edit draft title while preserving identity | [OBSERVED] | Designer | P0 | [BLUE-FEAT-703](features/bc-01-study-definition.md) |
| BLUE-FEAT-704 | bc-01 Study definition | Organize study parts | [OBSERVED] | Designer | P1 | [BLUE-FEAT-704](features/bc-01-study-definition.md) |
| BLUE-FEAT-705 | bc-01 Study definition | Define treatment arms | [OBSERVED] | Designer | P1 | [BLUE-FEAT-705](features/bc-01-study-definition.md) |
| BLUE-FEAT-706 | bc-01 Study definition | Define cohorts and branches | [OBSERVED] | Designer | P1 | [BLUE-FEAT-706](features/bc-01-study-definition.md) |
| BLUE-FEAT-707 | bc-01 Study definition | Order study epochs | [OBSERVED] | Designer | P1 | [BLUE-FEAT-707](features/bc-01-study-definition.md) |
| BLUE-FEAT-708 | bc-01 Study definition | Place study design elements | [OBSERVED] | Designer | P1 | [BLUE-FEAT-708](features/bc-01-study-definition.md) |
| BLUE-FEAT-709 | bc-01 Study definition | Specify planned population | [OBSERVED] | Designer | P1 | [BLUE-FEAT-709](features/bc-01-study-definition.md) |
| BLUE-FEAT-710 | bc-01 Study definition | Specify interventions | [OBSERVED] | Designer | P1 | [BLUE-FEAT-710](features/bc-01-study-definition.md) |
| BLUE-FEAT-711 | bc-01 Study definition | Associate objectives and endpoints | [OBSERVED] | Designer | P1 | [BLUE-FEAT-711](features/bc-01-study-definition.md) |
| BLUE-FEAT-712 | bc-01 Study definition | Specify eligibility criteria | [OBSERVED] | Designer | P1 | [BLUE-FEAT-712](features/bc-01-study-definition.md) |
| BLUE-FEAT-714 | bc-02 Review, release and amendment | Create a minor review snapshot | [OBSERVED] | Designer, publisher | P0 | [BLUE-FEAT-714](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-715 | bc-02 Review, release and amendment | Lock a major publication snapshot | [OBSERVED] | Publisher | P0 | [BLUE-FEAT-715](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-716 | bc-02 Review, release and amendment | Reopen for amendment | [OBSERVED] | Designer, publisher | P0 | [BLUE-FEAT-716](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-717 | bc-02 Review, release and amendment | Read an explicit historical version | [OBSERVED] | Reviewer, publisher, integration consumer | P0 | [BLUE-FEAT-717](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-718 | bc-02 Review, release and amendment | Release a study bundle | [OBSERVED] | Publisher | P0 | [BLUE-FEAT-718](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-719 | bc-02 Review, release and amendment | Inspect change history | [OBSERVED] | Reviewer, designer | P0 | [BLUE-FEAT-719](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-721 | bc-02 Review, release and amendment | Check release authority | [INFERRED: Low] | Publisher, reviewer | P0 | [BLUE-FEAT-721](features/bc-02-review-release-and-amendment.md) |
| BLUE-FEAT-722 | bc-03 Terminology and standards | Browse terminology catalogues | [OBSERVED] | Standards steward, designer | P2 | [BLUE-FEAT-722](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-723 | bc-03 Terminology and standards | Ingest a terminology release | [INFERRED: Medium] | Standards steward | P1 | [BLUE-FEAT-723](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-724 | bc-03 Terminology and standards | Identify extension lineage | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-724](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-725 | bc-03 Terminology and standards | Pin one release per catalogue | [OBSERVED] | Designer, standards steward | P0 | [BLUE-FEAT-725](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-726 | bc-03 Terminology and standards | Replace a terminology pin | [OBSERVED] | Designer, standards steward | P1 | [BLUE-FEAT-726](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-727 | bc-03 Terminology and standards | Clear an explicit pin | [OBSERVED] | Designer, standards steward | P1 | [BLUE-FEAT-727](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-728 | bc-03 Terminology and standards | Report missing terminology | [OBSERVED] | Designer, standards steward | P0 | [BLUE-FEAT-728](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-729 | bc-03 Terminology and standards | Review terminology change history | [OBSERVED] | Designer, standards steward | P0 | [BLUE-FEAT-729](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-730 | bc-03 Terminology and standards | Resolve an unpinned snapshot release | [OBSERVED] | Designer, standards steward | P0 | [BLUE-FEAT-730](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-731 | bc-03 Terminology and standards | Inspect historical vocabulary | [OBSERVED] | Designer, standards steward | P0 | [BLUE-FEAT-731](features/bc-03-terminology-and-standards.md) |
| BLUE-FEAT-732 | bc-04 Reusable design definitions | Browse reusable definitions | [OBSERVED] | Standards steward, designer | P2 | [BLUE-FEAT-732](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-733 | bc-04 Reusable design definitions | Select a syntax template | [OBSERVED] | Designer | P1 | [BLUE-FEAT-733](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-734 | bc-04 Reusable design definitions | Define activity grouping | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-734](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-735 | bc-04 Reusable design definitions | Create an activity definition | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-735](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-736 | bc-04 Reusable design definitions | Define an activity instance | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-736](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-737 | bc-04 Reusable design definitions | Maintain activity instructions | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-737](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-738 | bc-04 Reusable design definitions | Approve a library draft | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-738](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-739 | bc-04 Reusable design definitions | Retire a library definition | [OBSERVED] | Standards steward | P2 | [BLUE-FEAT-739](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-740 | bc-04 Reusable design definitions | Request a study activity | [OBSERVED] | Designer | P1 | [BLUE-FEAT-740](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-741 | bc-04 Reusable design definitions | Submit an activity request | [OBSERVED] | Designer | P1 | [BLUE-FEAT-741](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-742 | bc-04 Reusable design definitions | Adopt a revised reusable definition | [INFERRED: Medium] | Designer | P0 | [BLUE-FEAT-742](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-743 | bc-04 Reusable design definitions | Inspect library revision history | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-743](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-765 | bc-04 Reusable design definitions | Resolve biomedical concept references | [OBSERVED] | Study designer | P0 | [BLUE-FEAT-765](features/bc-04-reusable-design-definitions.md) |
| BLUE-FEAT-744 | bc-05 Schedule of activities | Classify visit occurrence | [OBSERVED] | Designer | P0 | [BLUE-FEAT-744](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-745 | bc-05 Schedule of activities | Set a global time origin | [OBSERVED] | Designer | P0 | [BLUE-FEAT-745](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-746 | bc-05 Schedule of activities | Apply one study timing unit | [OBSERVED] | Designer | P0 | [BLUE-FEAT-746](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-747 | bc-05 Schedule of activities | Anchor a visit to another visit | [OBSERVED] | Designer | P0 | [BLUE-FEAT-747](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-748 | bc-05 Schedule of activities | Specify visit windows | [OBSERVED] | Designer | P0 | [BLUE-FEAT-748](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-749 | bc-05 Schedule of activities | Specify repeating visits | [INFERRED: Medium] | Designer | P2 | [BLUE-FEAT-749](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-750 | bc-05 Schedule of activities | Assign an activity to a visit | [OBSERVED] | Designer | P2 | [BLUE-FEAT-750](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-751 | bc-05 Schedule of activities | Edit activity assignments in bulk | [OBSERVED] | Designer | P2 | [BLUE-FEAT-751](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-752 | bc-05 Schedule of activities | Group schedule rows | [OBSERVED] | Designer, reviewer | P1 | [BLUE-FEAT-752](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-753 | bc-05 Schedule of activities | Annotate the schedule | [OBSERVED] | Designer, reviewer | P1 | [BLUE-FEAT-753](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-754 | bc-05 Schedule of activities | Preview protocol schedule | [OBSERVED] | Designer, reviewer | P1 | [BLUE-FEAT-754](features/bc-05-schedule-of-activities.md) |
| BLUE-FEAT-756 | bc-06 Design exchange and validation | Retrieve a structured USDM design | [OBSERVED] | Publisher, integration consumer | P0 | [BLUE-FEAT-756](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-757 | bc-06 Design exchange and validation | Export ODM form metadata | [OBSERVED] | Publisher, integration consumer | P0 | [BLUE-FEAT-757](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-758 | bc-06 Design exchange and validation | Import ODM form metadata | [INFERRED: Medium] | Standards steward | P0 | [BLUE-FEAT-758](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-759 | bc-06 Design exchange and validation | Browse CDASH implementation guidance | [OBSERVED] | Integration consumer | P0 | [BLUE-FEAT-759](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-760 | bc-06 Design exchange and validation | Hand off protocol design content | [INFERRED: Medium] | Publisher, integration consumer | P2 | [BLUE-FEAT-760](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-761 | bc-06 Design exchange and validation | Export a study transfer package | [INFERRED: Medium] | Transfer operator | P1 | [BLUE-FEAT-761](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-762 | bc-06 Design exchange and validation | Import a study transfer package | [INFERRED: Medium] | Transfer operator | P1 | [BLUE-FEAT-762](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-763 | bc-06 Design exchange and validation | Prevalidate a template | [INFERRED: Medium] | Designer | P1 | [BLUE-FEAT-763](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-764 | bc-06 Design exchange and validation | Report item errors for batch edits | [OBSERVED] | Designer | P0 | [BLUE-FEAT-764](features/bc-06-design-exchange-and-validation.md) |
| BLUE-FEAT-766 | bc-07 Capture definition projection | Resolve form inputs | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-766](features/bc-07-capture-definition-projection.md) |
| BLUE-FEAT-767 | bc-07 Capture definition projection | Project capture items and response codes | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-767](features/bc-07-capture-definition-projection.md) |
| BLUE-FEAT-768 | bc-07 Capture definition projection | Export structured and annotated forms | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-768](features/bc-07-capture-definition-projection.md) |
| BLUE-FEAT-769 | bc-08 Tabulation metadata | Project trial design definitions | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-769](features/bc-08-tabulation-metadata.md) |
| BLUE-FEAT-770 | bc-08 Tabulation metadata | Produce variable metadata and dataset shells | [OBSERVED] | Standards steward | P1 | [BLUE-FEAT-770](features/bc-08-tabulation-metadata.md) |
| BLUE-FEAT-771 | bc-08 Tabulation metadata | Apply supported capture-to-tabulation mappings | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-771](features/bc-08-tabulation-metadata.md) |
| BLUE-FEAT-772 | bc-09 Artifact lineage and conformance | Link outputs to source revisions | [INFERRED: Medium] | Standards steward | P0 | [BLUE-FEAT-772](features/bc-09-artifact-lineage-and-conformance.md) |
| BLUE-FEAT-773 | bc-09 Artifact lineage and conformance | Report mapping and semantic loss | [INFERRED: Medium] | Standards steward | P0 | [BLUE-FEAT-773](features/bc-09-artifact-lineage-and-conformance.md) |
| BLUE-FEAT-774 | bc-09 Artifact lineage and conformance | Distinguish structural and rule results | [OBSERVED] | Standards steward | P0 | [BLUE-FEAT-774](features/bc-09-artifact-lineage-and-conformance.md) |
| BLUE-FEAT-775 | bc-09 Artifact lineage and conformance | Review revision impact | [INFERRED: Medium] | Standards steward | P0 | [BLUE-FEAT-775](features/bc-09-artifact-lineage-and-conformance.md) |
| BLUE-FEAT-776 | bc-10 Concept set design | Search vocabulary | [OBSERVED] | Researcher | P1 | [BLUE-FEAT-776](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-777 | bc-10 Concept set design | Select concepts | [OBSERVED] | Researcher | P1 | [BLUE-FEAT-777](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-778 | bc-10 Concept set design | Mark explicit exclusions | [OBSERVED] | Researcher | P1 | [BLUE-FEAT-778](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-779 | bc-10 Concept set design | Configure relationship expansion | [OBSERVED] | Researcher | P1 | [BLUE-FEAT-779](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-780 | bc-10 Concept set design | Preview resolved membership | [OBSERVED] | Researcher | P1 | [BLUE-FEAT-780](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-781 | bc-10 Concept set design | Compare concept sets | [OBSERVED] | Researcher | P2 | [BLUE-FEAT-781](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-782 | bc-10 Concept set design | Exchange set expressions | [OBSERVED] | Researcher | P2 | [BLUE-FEAT-782](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-783 | bc-10 Concept set design | Inspect set versions and metadata | [OBSERVED] | Researcher | P2 | [BLUE-FEAT-783](features/bc-10-concept-set-design.md) |
| BLUE-FEAT-784 | bc-11 Observational cohort design | Define index events | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-784](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-785 | bc-11 Observational cohort design | Specify prior and subsequent observation | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-785](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-786 | bc-11 Observational cohort design | Compose nested eligibility groups | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-786](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-787 | bc-11 Observational cohort design | Author inclusion rules | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-787](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-788 | bc-11 Observational cohort design | Represent absence of qualifying events | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-788](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-789 | bc-11 Observational cohort design | Specify occurrence counting | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-789](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-790 | bc-11 Observational cohort design | Configure relative day windows | [OBSERVED] | Study designer | P0 | [BLUE-FEAT-790](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-791 | bc-11 Observational cohort design | Choose an end strategy | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-791](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-792 | bc-11 Observational cohort design | Specify censoring criteria | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-792](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-793 | bc-11 Observational cohort design | Save and inspect definition versions | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-793](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-794 | bc-11 Observational cohort design | Exchange cohort definitions | [OBSERVED] | Study designer | P2 | [BLUE-FEAT-794](features/bc-11-observational-cohort-design.md) |
| BLUE-FEAT-795 | bc-12 Comparative study design | Select a target cohort | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-795](features/bc-12-comparative-study-design.md) |
| BLUE-FEAT-796 | bc-12 Comparative study design | Select a comparator cohort | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-796](features/bc-12-comparative-study-design.md) |
| BLUE-FEAT-797 | bc-12 Comparative study design | Select outcome cohorts | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-797](features/bc-12-comparative-study-design.md) |
| BLUE-FEAT-798 | bc-12 Comparative study design | Save a comparison design | [OBSERVED] | Study designer | P1 | [BLUE-FEAT-798](features/bc-12-comparative-study-design.md) |
| BLUE-FEAT-799 | bc-12 Comparative study design | Gate observational handoff on saved design | [OBSERVED] | Study designer | P0 | [BLUE-FEAT-799](features/bc-12-comparative-study-design.md) |
