import type {
  KriPolicySummary,
  KriSignalEvaluationSummary,
} from "../../src/composables/useAssureKriQueries";

export const KRI_TEST_TENANT_ID = "01950000-0000-7000-8000-000000000001";
export const KRI_TEST_STUDY_ID = "01950000-0000-7000-8000-000000000002";
export const KRI_TEST_POLICY_ID = "01950000-0000-7000-8000-000000000030";
export const KRI_TEST_EVAL_ID = "01950000-0000-7000-8000-000000000040";

export function createSampleKriPolicy(
  overrides: Partial<KriPolicySummary> = {}
): KriPolicySummary {
  return {
    policy_id: KRI_TEST_POLICY_ID,
    tenant_key: { value: KRI_TEST_TENANT_ID },
    study_key: { value: KRI_TEST_STUDY_ID },
    policy_code: "KRI-PD-01",
    title: "Protocol Deviation Rate",
    measure_type: "Proportion",
    denominator_unit: "Participants",
    grouping_level: "Site",
    comparison_method: "ZScore",
    warning_threshold: 0.05,
    severe_threshold: 0.075,
    minimum_accrual_support: 5,
    weight: 1,
    audit_block_hash: "sha256:pol",
    created_at_utc: "2026-12-01T10:00:00Z",
    ...overrides,
  };
}

export function createSampleKriEvaluation(
  overrides: Partial<KriSignalEvaluationSummary> = {}
): KriSignalEvaluationSummary {
  return {
    evaluation_id: KRI_TEST_EVAL_ID,
    tenant_key: { value: KRI_TEST_TENANT_ID },
    study_key: { value: KRI_TEST_STUDY_ID },
    policy_id: KRI_TEST_POLICY_ID,
    snapshot_label: "Q4-2026",
    study_mean_rate: 0.042,
    composite_risk_score: 1.84,
    warning_group_count: 1,
    severe_group_count: 1,
    insufficient_accrual_group_count: 0,
    delta_from_prior_composite_score: 0.22,
    group_results: [
      {
        group_code: "Site 104 Boston",
        eligible_participant_count: 25,
        numerator: 2,
        denominator: 25,
        rate: 0.08,
        comparison_score: 2.4,
        risk_classification: "Severe",
        meets_minimum_accrual: true,
        weighted_contribution: 1.84,
        evidence_cohort_participants: [],
      },
    ],
    audit_block_hash: "sha256:eval",
    evaluated_at_utc: "2026-12-09T14:10:00Z",
    ...overrides,
  };
}
