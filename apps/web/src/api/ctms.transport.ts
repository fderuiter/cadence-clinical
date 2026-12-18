import { buildAuditHeaders, CHANGE_REASON_HEADER } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "./client";
import type {
  BatchCertifyRequest,
  BatchCertifyResponse,
  DelegationRecord,
  DelegationTaskRequest,
  DoaLog,
  DoaSignOffRequest,
  GeneratedVisitLetter,
  ListMonitoringVisitsQuery,
  ListSiteMilestonesQuery,
  MonitoringVisit,
  MonitoringVisitComplete,
  MonitoringVisitCreate,
  RevokeDelegationRequest,
  SignedMutationOptions,
  SiteGreenlightGate,
  SiteMilestone,
  SiteMilestoneCreate,
  SiteMilestoneUpdate,
  SiteVisitLetterModel,
  VisitLetterCompilationResult,
} from "./ctmsApi";
import type { paths } from "./generated/ctms";

const client = createOpenApiClient<paths>();

export function executeEvaluateSiteGreenlight(
  siteId: string,
  studyId: string,
  countryCode?: string
): Promise<SiteGreenlightGate> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/startup/sites/{siteId}/greenlight", {
      params: {
        path: { siteId },
        query: {
          study_id: studyId,
          country_code: countryCode || undefined,
        },
      },
    })
  );
}

export function executeCertifySiteGreenlight(
  siteId: string,
  studyId: string,
  changeReason: string,
  countryCode?: string,
  sigToken?: string
): Promise<SiteGreenlightGate> {
  const auditHeaders = buildAuditHeaders({ changeReason, sigToken });
  return unwrapResponse(
    client.POST("/api/v1/ctms/startup/sites/{siteId}/greenlight/certify", {
      params: {
        path: { siteId },
        query: {
          study_id: studyId,
          country_code: countryCode || undefined,
        },
        header: {
          [CHANGE_REASON_HEADER]: auditHeaders[CHANGE_REASON_HEADER],
        },
      },
      headers: auditHeaders,
    })
  );
}

export function executeGetCountryGreenlightMatrix(
  studyId: string,
  countryCode: string
): Promise<SiteGreenlightGate[]> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/startup/matrix", {
      params: {
        query: {
          study_id: studyId,
          country_code: countryCode,
        },
      },
    })
  );
}

export function executeBatchCertifyCountrySites(
  payload: BatchCertifyRequest,
  changeReason: string,
  sigToken?: string
): Promise<BatchCertifyResponse> {
  const auditHeaders = buildAuditHeaders({ changeReason, sigToken });
  return unwrapResponse(
    client.POST("/api/v1/ctms/startup/matrix/batch-certify", {
      params: {
        header: {
          [CHANGE_REASON_HEADER]: auditHeaders[CHANGE_REASON_HEADER],
        },
      },
      body: payload,
      headers: auditHeaders,
    })
  );
}

export function executeListSiteMilestones(
  query: ListSiteMilestonesQuery = {}
): Promise<SiteMilestone[]> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/site-milestones", {
      params: {
        query: {
          study_id: (query.studyId ?? query.study_id) || undefined,
          site_id: (query.siteId ?? query.site_id) || undefined,
        },
      },
    })
  );
}

export function executeCreateSiteMilestone(
  payload: SiteMilestoneCreate,
  changeReason?: string
): Promise<SiteMilestone> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/site-milestones", {
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeUpdateSiteMilestone(
  milestoneId: string,
  payload: SiteMilestoneUpdate,
  changeReason?: string
): Promise<SiteMilestone> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.PUT("/api/v1/ctms/site-milestones/{milestone_id}", {
      params: { path: { milestone_id: milestoneId } },
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeListMonitoringVisits(
  query: ListMonitoringVisitsQuery = {}
): Promise<MonitoringVisit[]> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/monitoring-visits", {
      params: {
        query: {
          study_id: (query.studyId ?? query.study_id) || undefined,
          site_id: (query.siteId ?? query.site_id) || undefined,
          cra_id: (query.craId ?? query.cra_id) || undefined,
          status: query.status || undefined,
        },
      },
    })
  );
}

export function executeScheduleMonitoringVisit(
  payload: MonitoringVisitCreate,
  changeReason?: string
): Promise<MonitoringVisit> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/monitoring-visits", {
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeCompleteMonitoringVisit(
  visitId: string,
  payload: MonitoringVisitComplete,
  changeReason?: string
): Promise<MonitoringVisit> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/monitoring-visits/{visit_id}/complete", {
      params: { path: { visit_id: visitId } },
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeSignOffMonitoringVisit(
  visitId: string,
  changeReason: string,
  sigToken?: string
): Promise<MonitoringVisit> {
  return unwrapResponse(
    client.POST("/api/v1/ctms/monitoring-visits/{visit_id}/sign-off", {
      params: { path: { visit_id: visitId } },
      headers: buildAuditHeaders({ changeReason, sigToken }),
    })
  );
}

export function executeListMonitoringVisitLetters(
  visitId: string
): Promise<GeneratedVisitLetter[]> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/monitoring-visits/{visit_id}/letters", {
      params: { path: { visit_id: visitId } },
    })
  );
}

export function executeCompileVisitLetter(
  templateName: string,
  payload: SiteVisitLetterModel,
  options: SignedMutationOptions = {}
): Promise<VisitLetterCompilationResult> {
  return unwrapResponse(
    client.POST("/api/v1/ctms/letters/compile", {
      params: { query: { templateName } },
      body: payload,
      headers: buildAuditHeaders({
        changeReason:
          options.changeReason ?? payload.reasonForChange ?? undefined,
        sigToken: options.sigToken,
      }),
    })
  );
}

export function executeGetSiteDoaLog(siteId: string): Promise<DoaLog> {
  return unwrapResponse(
    client.GET("/api/v1/ctms/doa/sites/{site_id}/log", {
      params: { path: { site_id: siteId } },
    })
  );
}

export function executeDelegateSiteTasks(
  payload: DelegationTaskRequest,
  changeReason?: string
): Promise<DelegationRecord> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/doa/delegate", {
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason ?? null,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeRevokeSiteTasks(
  payload: RevokeDelegationRequest,
  changeReason?: string
): Promise<DelegationRecord> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/doa/revoke", {
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason ?? null,
      },
      headers: buildAuditHeaders({ changeReason: reason }),
    })
  );
}

export function executeSignOffDelegation(
  payload: DoaSignOffRequest,
  changeReason?: string,
  signatureToken?: string
): Promise<DelegationRecord> {
  const reason = changeReason ?? payload.reason_for_change ?? undefined;
  return unwrapResponse(
    client.POST("/api/v1/ctms/doa/sign-off", {
      body: {
        ...payload,
        reason_for_change: payload.reason_for_change ?? reason ?? null,
      },
      headers: buildAuditHeaders({
        changeReason: reason,
        sigToken: signatureToken,
      }),
    })
  );
}
