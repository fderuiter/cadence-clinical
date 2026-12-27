import type { AmendmentBlastRadiusReport } from "../composables/useBlueprintQueries";

// Nothing collected was examined unless Kernel compared the two versions, and
// a missing comparison must never read as a safe one.
export type EvidenceState = "preserved" | "at-risk" | "not-assessed";
export const evidenceStates: Record<
  EvidenceState,
  { badge: string; badgeClass: string; banner: string }
> = {
  preserved: {
    badge: "Preserved",
    badgeClass: "clinical-badge--verified",
    banner: "Evidence Preserved",
  },
  "at-risk": {
    badge: "Regression Risk",
    badgeClass: "clinical-badge--error",
    banner: "Regression Alert",
  },
  "not-assessed": {
    badge: "Not assessed",
    badgeClass: "clinical-badge--warning",
    banner: "Evidence Not Assessed",
  },
};
export const riskReasonLabels: Record<string, string> = {
  not_assessed: "nothing was compared; promote both versions and run it again",
  earlier_rule: "assessed under an earlier rule; run it again",
  no_baseline: "no earlier version to compare with",
  baseline_unverified: "the baseline version was never promoted",
  target_unverified: "the target version was never promoted",
  historical_view: "assessed as of an earlier time",
  assessment_incomplete: "the comparison was incomplete",
  evidence_masked: "some affected evidence is hidden from you",
  visit_removed: "a visit is removed",
  form_removed: "a form is removed",
  element_removed: "part of the design is removed",
  collected_evidence_affected: "collected data depends on the change",
  design_gap: "the amended design has an error",
  projection_affected: "dataset records change",
  validation_error_opened: "collected data now fails a check",
  edit_check_regressed: "an edit check behaves differently",
};

export function riskReasons(report: AmendmentBlastRadiusReport): string {
  return (report.evidence_risk_reasons ?? [])
    .map((reason) => riskReasonLabels[reason] ?? reason.replaceAll("_", " "))
    .join("; ");
}

export function evidenceState(
  report: AmendmentBlastRadiusReport
): EvidenceState {
  if (
    !report.simulation_result_hash ||
    report.evidence_risk_reasons?.includes("earlier_rule")
  ) {
    return "not-assessed";
  }
  return report.preserves_prior_evidence ? "preserved" : "at-risk";
}

export function participantCount(report: AmendmentBlastRadiusReport): string {
  return report.affected_participant_count?.toString() ?? "Not assessed";
}
