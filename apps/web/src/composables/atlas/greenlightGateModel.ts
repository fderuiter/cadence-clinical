import type { SiteGreenlightStatus } from "../../api/atlasApi";

export interface GreenlightGateShape {
  study_id: string;
  site_id: string;
  country_code: string;
  facet_regulatory_irb: boolean;
  facet_cta_budget: boolean;
  facet_eisf_baseline: boolean;
  facet_doa_log: boolean;
  facet_staff_training: boolean;
  facet_ip_release: boolean;
  is_compliant: boolean;
  overall_status: string;
  greenlight_certified_by: string | null;
  greenlight_certified_at: string | null;
  readiness_revision: string | null;
  blocking_reasons: string[];
}

function hasFacet(missing: Set<string>, token: string): boolean {
  for (const item of missing) if (item.includes(token)) return false;
  return true;
}

function resolveGreenlightFacets(
  isCertified: boolean,
  missingUpper: Set<string>
) {
  return {
    facet_regulatory_irb: isCertified || hasFacet(missingUpper, "REGULATORY"),
    facet_cta_budget: isCertified || hasFacet(missingUpper, "CONTRACT"),
    facet_eisf_baseline: isCertified || hasFacet(missingUpper, "DOCUMENT"),
    facet_doa_log: isCertified || hasFacet(missingUpper, "DELEGAT"),
    facet_staff_training: isCertified || hasFacet(missingUpper, "TRAIN"),
    facet_ip_release: isCertified || hasFacet(missingUpper, "SUPPLY"),
  };
}

function resolveCertifiedMeta(
  status: SiteGreenlightStatus,
  isCertified: boolean
) {
  if (!isCertified) {
    return {
      greenlight_certified_by: status.certified_by ?? null,
      greenlight_certified_at: status.certified_at_utc ?? null,
    };
  }
  return {
    greenlight_certified_by: status.certified_by ?? "Atlas Certified",
    greenlight_certified_at: status.certified_at_utc ?? status.evaluated_at_utc,
  };
}

export function mapAtlasStatusToGate(
  status: SiteGreenlightStatus,
  fallbackStudy: string,
  fallbackSite: string
): GreenlightGateShape {
  const missingList = status.unfulfilled_facets ?? [];
  const missingUpper = new Set(missingList.map((f) => f.toUpperCase()));
  const isCertified = status.is_greenlit || status.status === "CERTIFIED";
  const allSatisfied = missingList.length === 0;
  const overallStatus = isCertified
    ? "CERTIFIED"
    : allSatisfied
      ? "READY"
      : "BLOCKED";
  return {
    study_id: status.study_code || fallbackStudy,
    site_id: status.site_code || fallbackSite,
    country_code: status.country_code || "US",
    ...resolveGreenlightFacets(isCertified, missingUpper),
    ...resolveCertifiedMeta(status, isCertified),
    readiness_revision: status.readiness_revision ?? null,
    is_compliant: allSatisfied || isCertified,
    overall_status: overallStatus,
    blocking_reasons: missingList,
  };
}

/** Gate shown for a site that has no Atlas greenlight record yet. Nothing is written until a user evaluates it. */
export function notEvaluatedGate(
  study: string,
  site: string,
  countryCode: string
): GreenlightGateShape {
  return {
    study_id: study,
    site_id: site,
    country_code: countryCode || "US",
    facet_regulatory_irb: false,
    facet_cta_budget: false,
    facet_eisf_baseline: false,
    facet_doa_log: false,
    facet_staff_training: false,
    facet_ip_release: false,
    is_compliant: false,
    overall_status: "NOT_EVALUATED",
    greenlight_certified_by: null,
    greenlight_certified_at: null,
    readiness_revision: null,
    blocking_reasons: [
      "Not yet evaluated. Select Evaluate readiness to record the first evaluation.",
    ],
  };
}

const GATE_FACET_KEYS = [
  "facet_regulatory_irb",
  "facet_cta_budget",
  "facet_eisf_baseline",
  "facet_doa_log",
  "facet_staff_training",
  "facet_ip_release",
] as const;

/** True when the readiness revision, facets, or overall status the signer saw differ from the current server state. */
export function greenlightGateChanged(
  shown: GreenlightGateShape,
  current: GreenlightGateShape
): boolean {
  return (
    (shown.readiness_revision ?? null) !==
      (current.readiness_revision ?? null) ||
    shown.overall_status !== current.overall_status ||
    GATE_FACET_KEYS.some((key) => Boolean(shown[key]) !== Boolean(current[key]))
  );
}
