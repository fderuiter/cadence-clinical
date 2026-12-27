// Views stay mounted while hidden, so what the feature modules drew into them by
// hand stays in the page until it is removed here.
const HAND_DRAWN_ELEMENT_IDS = [
  "questionnaire-title",
  "questionnaire-desc",
  "questionnaire-form-container",
  "consent-template-title",
  "consent-metadata-display",
  "consent-clauses-container",
  "consent-questions-container",
  "compliance-rate-pct",
  "compliance-completed-count",
  "compliance-pending-count",
  "compliance-overdue-count",
  "portal-ledger-timeline",
];

export function clearHandDrawnViews() {
  for (const id of HAND_DRAWN_ELEMENT_IDS) {
    document.getElementById(id)?.replaceChildren();
  }
}
