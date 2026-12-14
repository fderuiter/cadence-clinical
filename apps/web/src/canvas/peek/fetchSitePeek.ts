import {
  kernelApi,
  type KernelSiteSummary,
  type KernelStudySiteSummary,
} from "../../api/kernelApi";
import {
  ctmsApi,
  type MonitoringVisit,
  type SiteGreenlightGate,
  type SiteMilestone,
} from "../../api/ctmsApi";
import { isRawIdentifier, sanitizeDisplayLabel } from "../entityPeekResolver";
import {
  findZoomStep,
  formatClinicalTimestampWithZone,
  humanizeStatus,
  isAccessDeniedError,
  restrictedSite,
  resolveSiteTimeZone,
  stripVersion,
  type SiteMonitoringRow,
  type SitePeekData,
} from "../entityPeekFormatters";
import { firstStr, settledArray } from "./peekHostHelpers";

function matchStudySite(
  studySites: KernelStudySiteSummary[],
  unpinned: string,
  nodeCode: string | null | undefined
): KernelStudySiteSummary | undefined {
  const lowerCode = firstStr(nodeCode).toLowerCase();
  return studySites.find(
    (s) =>
      stripVersion(s.study_site_ref) === unpinned ||
      stripVersion(s.site_ref) === unpinned ||
      stripVersion(s.ref) === unpinned ||
      (lowerCode !== "" && s.site_code.toLowerCase() === lowerCode)
  );
}

function matchDirectorySite(
  allSites: KernelSiteSummary[],
  unpinned: string,
  nodeCode: string | null | undefined,
  studySiteCode: string | undefined
): KernelSiteSummary | undefined {
  const lowerNode = firstStr(nodeCode).toLowerCase();
  const lowerStudy = firstStr(studySiteCode).toLowerCase();
  return allSites.find(
    (s) =>
      stripVersion(s.ref) === unpinned ||
      (lowerNode !== "" && s.code.toLowerCase() === lowerNode) ||
      (lowerStudy !== "" && s.code.toLowerCase() === lowerStudy)
  );
}

function formatGreenlightSummary(
  greenlight: SiteGreenlightGate | null
): string {
  if (!greenlight) return "";
  const pct = Number(greenlight.readiness_percentage);
  const score = Number.isFinite(pct) ? `${Math.round(pct)}% ready` : "";
  const statusText = humanizeStatus(greenlight.overall_status);
  return [statusText, score].filter(Boolean).join(" · ");
}

function mapMonitoringVisits(
  rawVisits: MonitoringVisit[],
  timeZone: string
): SiteMonitoringRow[] {
  return rawVisits.slice(0, 4).map((v, idx) => ({
    id: v.id || `visit-${idx}`,
    visitType: humanizeStatus(v.visit_type || "Monitoring visit"),
    statusLabel: humanizeStatus(v.status),
    timestampLabel: formatClinicalTimestampWithZone(
      v.actual_date || v.scheduled_date,
      timeZone
    ),
  }));
}

async function fetchSiteCtmsContext(
  studyCode: string,
  siteCode: string,
  country: string
) {
  const canQuery = Boolean(studyCode && siteCode && !isRawIdentifier(siteCode));
  if (!canQuery) {
    return {
      greenlight: null as SiteGreenlightGate | null,
      milestones: [] as SiteMilestone[],
      visits: [] as MonitoringVisit[],
    };
  }
  const [greenlightResult, milestonesResult, visitsResult] =
    await Promise.allSettled([
      typeof ctmsApi.evaluateSiteGreenlight === "function"
        ? ctmsApi.evaluateSiteGreenlight(
            siteCode,
            studyCode,
            country || undefined
          )
        : Promise.resolve(null as SiteGreenlightGate | null),
      typeof ctmsApi.listSiteMilestones === "function"
        ? ctmsApi.listSiteMilestones({ studyId: studyCode, siteId: siteCode })
        : Promise.resolve([] as SiteMilestone[]),
      typeof ctmsApi.listMonitoringVisits === "function"
        ? ctmsApi.listMonitoringVisits({ studyId: studyCode, siteId: siteCode })
        : Promise.resolve([] as MonitoringVisit[]),
    ]);
  return {
    greenlight:
      greenlightResult.status === "fulfilled" ? greenlightResult.value : null,
    milestones: settledArray(milestonesResult),
    visits: settledArray(visitsResult),
  };
}

async function fetchSiteCatalogs(studyCode: string) {
  const [studySitesResult, allSitesResult] = await Promise.allSettled([
    studyCode && typeof kernelApi.listStudySites === "function"
      ? kernelApi.listStudySites(studyCode)
      : Promise.resolve([] as KernelStudySiteSummary[]),
    typeof kernelApi.listSites === "function"
      ? kernelApi.listSites()
      : Promise.resolve([] as KernelSiteSummary[]),
  ]);
  return {
    studySites: settledArray(studySitesResult),
    allSites: settledArray(allSitesResult),
  };
}

function countCompletedMilestones(milestones: SiteMilestone[]): number {
  return milestones.filter(
    (m) => String(m.status || "").toLowerCase() === "completed"
  ).length;
}

function resolveSiteInstitution(
  s: KernelStudySiteSummary | undefined,
  d: KernelSiteSummary | undefined
) {
  return {
    institutionName: sanitizeDisplayLabel(
      firstStr(s?.institution_name, d?.institution_name),
      ""
    ),
    institutionCode: sanitizeDisplayLabel(
      firstStr(s?.institution_code, d?.institution_code),
      ""
    ),
  };
}

function assembleSitePeekData(params: {
  node: Awaited<ReturnType<typeof kernelApi.getNode>> | null;
  matchedStudySite: KernelStudySiteSummary | undefined;
  matchedDirSite: KernelSiteSummary | undefined;
  siteCode: string;
  studyCode: string;
  country: string;
  timeZone: string;
  ctms: Awaited<ReturnType<typeof fetchSiteCtmsContext>>;
}): SitePeekData {
  const {
    node,
    matchedStudySite: s,
    matchedDirSite: d,
    siteCode,
    studyCode,
    country,
    timeZone,
    ctms,
  } = params;
  const fallbackStatus = d?.is_active === false ? "Inactive" : "Active";
  const institution = resolveSiteInstitution(s, d);
  return {
    accessState: "ok",
    siteCode,
    siteName: sanitizeDisplayLabel(
      firstStr(s?.site_name, d?.name, node?.title),
      siteCode
    ),
    statusLabel: humanizeStatus(
      firstStr(s?.status, node?.status, fallbackStatus)
    ),
    studyCode: firstStr(s?.study_code, studyCode),
    institutionName: institution.institutionName,
    institutionCode: institution.institutionCode,
    country,
    timeZone,
    greenlightSummary: formatGreenlightSummary(ctms.greenlight),
    milestoneCount: ctms.milestones.length,
    completedMilestoneCount: countCompletedMilestones(ctms.milestones),
    monitoringVisits: mapMonitoringVisits(ctms.visits, timeZone),
  };
}

async function buildSitePeekData(params: {
  node: Awaited<ReturnType<typeof kernelApi.getNode>> | null;
  zoomSiteLabel: string;
  studyCode: string;
  unpinned: string;
  fallbackLabel: string;
}): Promise<SitePeekData> {
  const { node, zoomSiteLabel, studyCode, unpinned, fallbackLabel } = params;
  const catalogs = await fetchSiteCatalogs(studyCode);
  const matchedStudySite = matchStudySite(
    catalogs.studySites,
    unpinned,
    node?.code
  );
  const matchedDirSite = matchDirectorySite(
    catalogs.allSites,
    unpinned,
    node?.code,
    matchedStudySite?.site_code
  );
  const siteCode = sanitizeDisplayLabel(
    firstStr(
      matchedStudySite?.site_code,
      matchedDirSite?.code,
      node?.code,
      zoomSiteLabel,
      fallbackLabel
    ),
    "Investigational site"
  );
  const country = firstStr(matchedStudySite?.country, matchedDirSite?.country);
  const timeZone = resolveSiteTimeZone(country);
  const ctms = await fetchSiteCtmsContext(studyCode, siteCode, country);

  return assembleSitePeekData({
    node,
    matchedStudySite,
    matchedDirSite,
    siteCode,
    studyCode,
    country,
    timeZone,
    ctms,
  });
}

export async function fetchSitePeek(
  nodeRef: string,
  fallbackStudyCode: string,
  fallbackLabel: string,
  signal?: AbortSignal
): Promise<SitePeekData> {
  if (nodeRef.startsWith("masked:")) {
    return restrictedSite("masked", fallbackStudyCode);
  }

  const readOptions = { signal };
  const [nodeResult, zoomResult] = await Promise.allSettled([
    kernelApi.getNode(nodeRef, readOptions),
    kernelApi.getZoomPath(nodeRef, readOptions),
  ]);

  if (
    nodeResult.status === "rejected" &&
    isAccessDeniedError(nodeResult.reason)
  ) {
    return restrictedSite("unauthorized", fallbackStudyCode);
  }
  if (nodeResult.status === "rejected" && zoomResult.status === "rejected") {
    throw nodeResult.reason;
  }

  const node = nodeResult.status === "fulfilled" ? nodeResult.value : null;
  if (node?.mask) {
    return restrictedSite("masked", fallbackStudyCode);
  }

  const zoomSteps = settledArray(zoomResult);
  const zoomStudy = findZoomStep(zoomSteps, "study");
  const zoomSite =
    findZoomStep(zoomSteps, "study_site") || findZoomStep(zoomSteps, "site");
  const studyCode = sanitizeDisplayLabel(
    firstStr(zoomStudy?.label, fallbackStudyCode),
    fallbackStudyCode
  );

  return buildSitePeekData({
    node,
    zoomSiteLabel: firstStr(zoomSite?.label),
    studyCode,
    unpinned: stripVersion(nodeRef),
    fallbackLabel,
  });
}
