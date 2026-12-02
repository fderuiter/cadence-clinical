/** Builds the step-up action path and semantic action for personal protocol training attestation. */
export function trainingAssignmentCompleteAction(assignmentId: string): string {
  return `/api/v1/training/assignments/${encodeURIComponent(assignmentId)}/complete`;
}

export const TRAINING_ASSIGNMENT_COMPLETE_SEMANTIC_ACTION =
  "training.assignment.complete";
