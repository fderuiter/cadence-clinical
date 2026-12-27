// The consent revision a diary submission must name (Beacon's consent gate).
import { state } from "../stores/state.js";

/**
 * Returns the revision of the participant's active signed consent, or `null`
 * when it is not known. Beacon refuses a submission that names any other
 * revision, and the newest published form is not always the one the participant
 * signed, so Beacon is asked first. The form on screen is only a fallback for
 * when Beacon can't be asked. A made-up revision would misstate which consent
 * the answers were given under, so there is no default.
 */
export async function resolveActiveConsentRevision(studyKey, dispatchApi) {
  if (state.session.token && studyKey) {
    try {
      const status = await dispatchApi(
        `api/v1/participant/studies/${encodeURIComponent(studyKey)}/eligibility`
      );
      const active =
        status?.activeConsentRevision ?? status?.active_consent_revision;
      if (typeof active === "string" && active.trim()) return active.trim();
    } catch (err) {
      console.warn("Could not confirm the active consent revision:", err);
    }
  }
  return state.consentContent?.consent_revision || null;
}
