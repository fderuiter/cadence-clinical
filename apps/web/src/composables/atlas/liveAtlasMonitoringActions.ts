import type { ClinicalSignatureSubmitPayload } from "ui/components";
import {
  ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasMonitoringReportSignatureAction,
} from "../../api/atlasApi";
import { requestStepUpSignature } from "../../api/signatureVerification";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasQueryClient,
  invalidateAtlasMonitoring,
} from "./queryClient";
import {
  normalizeAtlasMonitoringStatus,
  type MappedMonitoringVisitRow,
} from "./liveAtlasMappers";
import type { useAtlasScopeResolver } from "./useAtlasScopeResolver";

type ScopeResolver = ReturnType<typeof useAtlasScopeResolver>;

export async function runLiveMonitoringLoad(
  resolver: ScopeResolver,
  studyInputValue: string,
  siteInputValue: string
): Promise<{ visits: MappedMonitoringVisitRow[]; guidance: string }> {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: studyInputValue,
    site: siteInputValue,
    requireSite: false,
  });
  if (scope.guidance || !scope.studyKey) {
    return { visits: [], guidance: scope.guidance };
  }
  const studyKey = scope.studyKey;
  const siteKey = scope.siteKey ?? undefined;
  const atlasVisits = await atlasQueryClient.fetchQuery({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "monitoring", studyKey, siteKey ?? ""],
    queryFn: () => atlasApi.listMonitoringVisits(studyKey, siteKey),
  });
  return {
    visits: atlasVisits.map((visit) => ({
      id: visit.visit_id,
      study_id: resolver.resolveStudyDisplayCode(
        typeof visit.study_key === "string" ? visit.study_key : null,
        scope.studyDisplayCode
      ),
      site_id: resolver.resolveSiteDisplayCode(
        typeof visit.site_key === "string" ? visit.site_key : null,
        scope.siteDisplayCode || "Selected site"
      ),
      cra_id: visit.monitor_actor_id,
      visit_type: visit.visit_type,
      scheduled_date: visit.scheduled_date_utc,
      actual_date: visit.completed_at_utc,
      status: normalizeAtlasMonitoringStatus(visit.status),
      findings: (visit.findings ?? []).map((text) => ({
        text,
        severity: "MINOR",
        resolution_status: "OPEN",
      })),
      reported_by: visit.reported_by ?? null,
      signature_receipt_id: visit.signature_receipt_id ?? null,
    })),
    guidance: "",
  };
}

export async function runLiveMonitoringSchedule(
  resolver: ScopeResolver,
  input: {
    tenantId: string;
    study: string;
    site: string;
    visitType: string;
    monitorActorId: string;
    scheduledDateUtc: string;
    reasonForChange: string;
  }
) {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: input.study,
    site: input.site,
    requireSite: true,
  });
  if (scope.guidance || !scope.studyKey || !scope.siteKey) {
    throw new Error(
      scope.guidance || "Could not resolve study and site codes."
    );
  }
  const result = await atlasApi.scheduleMonitoringVisit({
    tenantKey: input.tenantId || scope.studyKey,
    studyKey: scope.studyKey,
    siteKey: scope.siteKey,
    visitType: input.visitType,
    monitorActorId: input.monitorActorId,
    scheduledDateUtc: input.scheduledDateUtc,
    findings: [],
    reasonForChange: input.reasonForChange,
  });
  invalidateAtlasMonitoring(scope.studyKey);
  return { result, siteDisplayCode: scope.siteDisplayCode };
}

export async function runLiveMonitoringReportFiling(
  resolver: ScopeResolver,
  params: {
    payload: ClinicalSignatureSubmitPayload;
    studyInput: string;
    visitId: string;
    findings: Array<{ severity: string; text: string }>;
    reasonForChange: string;
    expectedVersionIndex?: number | null;
  }
) {
  const resolvedStudy = await resolver.resolveStudyScope(params.studyInput);
  const verification = await requestStepUpSignature({
    username: params.payload.username,
    password: params.payload.password,
    totp: params.payload.totp,
    action: buildAtlasMonitoringReportSignatureAction(
      params.visitId,
      params.expectedVersionIndex
    ),
    semanticAction: ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  });
  const result = await atlasApi.fileMonitoringReport({
    visitId: params.visitId,
    studyKey: resolvedStudy?.key,
    findings: params.findings.map((f) => `${f.severity}: ${f.text}`),
    reasonForChange: params.reasonForChange,
    sigToken: verification.sig_token,
    expectedVersionIndex: params.expectedVersionIndex,
  });
  if (resolvedStudy?.key) invalidateAtlasMonitoring(resolvedStudy.key);
  return result;
}
