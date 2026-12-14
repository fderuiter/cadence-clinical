import {
  kernelApi,
  type KernelEnrollmentSchedule,
  type KernelNode,
  type KernelStudySiteSummary,
} from "../../api/kernelApi";
import { executionApi } from "../../api/executionApi";
import {
  ecrfQueriesApi,
  type FormQueryResponse,
} from "../../api/ecrfQueriesApi";
import { isRawIdentifier, sanitizeDisplayLabel } from "../entityPeekResolver";
import {
  findZoomStep,
  formatClinicalTimestampWithZone,
  humanizeStatus,
  humanizeWindowStatus,
  isAccessDeniedError,
  restrictedSubject,
  resolveSiteTimeZone,
  stripVersion,
  type SubjectAttentionItem,
  type SubjectPeekData,
  type SubjectVisitRow,
} from "../entityPeekFormatters";
import { firstStr } from "./peekHostHelpers";

function settledValue<T>(result: PromiseSettledResult<T>, fallback: T): T {
  return result.status === "fulfilled" ? result.value : fallback;
}

function settledArray<T>(result: PromiseSettledResult<T[]>): T[] {
  return result.status === "fulfilled" && Array.isArray(result.value)
    ? result.value
    : [];
}

function matchSubjectSite(
  studySites: KernelStudySiteSummary[],
  resolvedSiteCode: string,
  zoomSiteRef: string,
  scheduleSiteRef: string
): KernelStudySiteSummary | undefined {
  const lower = resolvedSiteCode.toLowerCase();
  const zoomUnpinned = zoomSiteRef ? stripVersion(zoomSiteRef) : "";
  const schedUnpinned = scheduleSiteRef ? stripVersion(scheduleSiteRef) : "";
  return studySites.find(
    (s) =>
      (lower !== "" && s.site_code.toLowerCase() === lower) ||
      (zoomUnpinned !== "" &&
        stripVersion(s.study_site_ref) === zoomUnpinned) ||
      (schedUnpinned !== "" && stripVersion(s.study_site_ref) === schedUnpinned)
  );
}

function buildSubjectVisits(
  schedule: KernelEnrollmentSchedule | null,
  timeZone: string
): SubjectVisitRow[] {
  return (schedule?.expected_visits || []).slice(0, 5).map((v) => ({
    id: v.activity_id || v.name,
    name: sanitizeDisplayLabel(v.name, "Scheduled visit"),
    statusLabel: humanizeWindowStatus(v.window_status),
    timestampLabel: formatClinicalTimestampWithZone(v.target_date, timeZone),
  }));
}

function buildSubjectAttention(openQueries: FormQueryResponse[]): {
  count: number;
  summary: string;
  items: SubjectAttentionItem[];
} {
  const items = openQueries.slice(0, 3).map((q) => {
    const firstMessage = firstStr(q.messages?.[0]?.text);
    const label = sanitizeDisplayLabel(
      firstStr(firstMessage, q.item_id, "Data discrepancy"),
      "Open data query"
    );
    return { id: q.query_id || label, summary: label };
  });
  const count = openQueries.length;
  if (count === 0) {
    return { count: 0, summary: "No open data queries", items };
  }
  const noun = count === 1 ? "query" : "queries";
  const lead = items[0]?.summary ? ` · ${items[0].summary}` : "";
  return { count, summary: `${count} open data ${noun}${lead}`, items };
}

function anyAccessDenied(results: PromiseSettledResult<unknown>[]): boolean {
  return results.some(
    (result) =>
      result.status === "rejected" && isAccessDeniedError(result.reason)
  );
}

async function fetchSubjectSupplemental(
  studyCode: string,
  subjectCode: string,
  nodeRef: string,
  signal?: AbortSignal
) {
  // Strictly omit treatment_group, randomization_seed, and investigational_product_id (Allocate blinding).
  const lookupKey = !isRawIdentifier(subjectCode)
    ? subjectCode
    : stripVersion(nodeRef).replace(/^[^:]+:/, "");
  const readOptions = { signal };

  const settled = await Promise.allSettled([
    lookupKey && typeof executionApi.getSubjectDetail === "function"
      ? executionApi.getSubjectDetail(lookupKey, readOptions)
      : Promise.resolve(null),
    studyCode &&
    typeof ecrfQueriesApi.listForStudy === "function" &&
    !isRawIdentifier(subjectCode)
      ? ecrfQueriesApi.listForStudy(
          studyCode,
          { status: "open", participant: subjectCode, limit: 5 },
          readOptions
        )
      : Promise.resolve([] as FormQueryResponse[]),
    studyCode && typeof kernelApi.listStudySites === "function"
      ? kernelApi.listStudySites(studyCode, readOptions)
      : Promise.resolve([] as KernelStudySiteSummary[]),
  ]);

  if (anyAccessDenied(settled)) {
    return {
      unauthorized: true as const,
      detail: null,
      openQueries: [] as FormQueryResponse[],
      studySites: [] as KernelStudySiteSummary[],
    };
  }

  const [detailResult, queriesResult, studySitesResult] = settled;
  const openQueries = settledArray(queriesResult).filter(
    (q) => !q.status || q.status === "open" || q.status === "answered"
  );
  return {
    unauthorized: false as const,
    detail: settledValue(detailResult, null),
    openQueries,
    studySites: settledArray(studySitesResult),
  };
}

function resolveSubjectSiteMeta(params: {
  schedule: KernelEnrollmentSchedule | null;
  detail: Awaited<ReturnType<typeof fetchSubjectSupplemental>>["detail"];
  studySites: KernelStudySiteSummary[];
  zoomSiteLabel: string;
  zoomSiteRef: string;
}) {
  const { schedule, detail, studySites, zoomSiteLabel, zoomSiteRef } = params;
  const resolvedSiteCode = sanitizeDisplayLabel(
    firstStr(detail?.site_id, schedule?.site_code, zoomSiteLabel),
    ""
  );
  const matchedSite = matchSubjectSite(
    studySites,
    resolvedSiteCode,
    zoomSiteRef,
    firstStr(schedule?.study_site_ref)
  );
  return {
    siteCode: firstStr(matchedSite?.site_code, resolvedSiteCode),
    siteName: firstStr(matchedSite?.site_name),
    siteRef: firstStr(
      matchedSite?.study_site_ref,
      schedule?.study_site_ref,
      zoomSiteRef
    ),
    timeZone: resolveSiteTimeZone(
      firstStr(matchedSite?.country, schedule?.country) || null
    ),
  };
}

function buildSubjectPeekData(params: {
  node: KernelNode | null;
  schedule: KernelEnrollmentSchedule | null;
  detail: Awaited<ReturnType<typeof fetchSubjectSupplemental>>["detail"];
  openQueries: FormQueryResponse[];
  studySites: KernelStudySiteSummary[];
  studyCode: string;
  subjectCode: string;
  zoomSiteLabel: string;
  zoomSiteRef: string;
}): SubjectPeekData {
  const { node, schedule, detail, openQueries, studyCode, subjectCode } =
    params;
  const site = resolveSubjectSiteMeta(params);
  const attention = buildSubjectAttention(openQueries);
  const rawStatus =
    firstStr(schedule?.enrollment_status, detail?.status, node?.status) ||
    undefined;

  return {
    accessState: "ok",
    subjectCode: sanitizeDisplayLabel(
      firstStr(detail?.subject_id, subjectCode),
      "Participant"
    ),
    statusLabel: humanizeStatus(rawStatus),
    studyCode: sanitizeDisplayLabel(
      firstStr(detail?.study_id, studyCode),
      studyCode
    ),
    siteCode: site.siteCode,
    siteName: site.siteName,
    siteRef: site.siteRef,
    timeZone: site.timeZone,
    protocolVersion: sanitizeDisplayLabel(detail?.active_protocol_version, ""),
    visits: buildSubjectVisits(schedule, site.timeZone),
    openQueryCount: attention.count,
    attentionSummary: attention.summary,
    attentionItems: attention.items,
  };
}

function resolveSubjectZoomMeta(
  zoomSteps: Awaited<ReturnType<typeof kernelApi.getZoomPath>>,
  node: KernelNode | null,
  fallbackStudyCode: string,
  fallbackLabel: string
) {
  const zoomStudy = findZoomStep(zoomSteps, "study");
  const zoomSite =
    findZoomStep(zoomSteps, "study_site") || findZoomStep(zoomSteps, "site");
  const zoomEnrollment = findZoomStep(zoomSteps, "enrollment");
  return {
    studyCode: sanitizeDisplayLabel(
      firstStr(zoomStudy?.label, fallbackStudyCode),
      fallbackStudyCode || "Study"
    ),
    subjectCode: sanitizeDisplayLabel(
      firstStr(node?.code, node?.title, zoomEnrollment?.label, fallbackLabel),
      "Participant"
    ),
    zoomSiteLabel: firstStr(zoomSite?.label),
    zoomSiteRef: firstStr(zoomSite?.ref),
  };
}

function throwIfAborted(signal?: AbortSignal): void {
  if (signal?.aborted)
    throw signal.reason ?? new DOMException("Aborted", "AbortError");
}

export async function fetchSubjectPeek(
  nodeRef: string,
  fallbackStudyCode: string,
  fallbackLabel: string,
  signal?: AbortSignal
): Promise<SubjectPeekData> {
  throwIfAborted(signal);
  if (nodeRef.startsWith("masked:"))
    return restrictedSubject("masked", fallbackStudyCode);

  const readOptions = { signal };
  const primaryResults = await Promise.allSettled([
    kernelApi.getNode(nodeRef, readOptions),
    kernelApi.getZoomPath(nodeRef, readOptions),
    kernelApi.getEnrollmentSchedule(nodeRef, readOptions),
  ]);
  throwIfAborted(signal);
  const [nodeResult, zoomResult, scheduleResult] = primaryResults;

  if (anyAccessDenied(primaryResults))
    return restrictedSubject("unauthorized", fallbackStudyCode);
  if (nodeResult.status === "rejected" && zoomResult.status === "rejected")
    throw nodeResult.reason;

  const node = settledValue(nodeResult, null);
  if (node?.mask) return restrictedSubject("masked", fallbackStudyCode);

  const schedule = settledValue(scheduleResult, null);
  const meta = resolveSubjectZoomMeta(
    settledArray(zoomResult),
    node,
    fallbackStudyCode,
    fallbackLabel
  );
  const supplemental = await fetchSubjectSupplemental(
    meta.studyCode,
    meta.subjectCode,
    nodeRef,
    signal
  );
  throwIfAborted(signal);

  if (supplemental.unauthorized)
    return restrictedSubject("unauthorized", fallbackStudyCode);

  return buildSubjectPeekData({ node, schedule, ...supplemental, ...meta });
}
