import { buildAuditHeaders } from "ui/transport";
import { requestGatewayStream } from "./gatewayTransport";
import type { components } from "./generated/ctms";

const loadCtmsTransport = () => import("./ctms.transport");

/**
 * Typed client for the .NET CTMS service, generated from docs/openapi/ctms_openapi.json (ADR-2610, ADR-2642, ADR-2643).
 *
 * Every CTMS call in the web app goes through this client: startup greenlight readiness and certification,
 * site milestones, monitoring visits and compiled signed letters, and Delegation of Authority (DoA) logs.
 */
type Schemas = components["schemas"];

export type SiteGreenlightGate = Schemas["Ctms_SiteGreenlightGateResponseDto"];
export type SiteGreenlightGateResponse = SiteGreenlightGate;
export type BatchCertifyRequest = Schemas["Ctms_BatchCertifyRequestDto"];
export type BatchCertifyResponse = Schemas["Ctms_BatchCertifyResponseDto"];
export type CertifiedSiteItem = Schemas["Ctms_CertifiedSiteItemDto"];

export type SiteMilestone = Schemas["Ctms_SiteMilestoneResponseDto"];
export type SiteMilestoneResponse = SiteMilestone;
export type SiteMilestoneCreate = Schemas["Ctms_SiteMilestoneCreateDto"];
export type SiteMilestoneUpdate = Schemas["Ctms_SiteMilestoneUpdateDto"];

export type MonitoringVisit = Schemas["Ctms_MonitoringVisitResponseDto"];
export type MonitoringVisitResponse = MonitoringVisit;
export type MonitoringVisitCreate = Schemas["Ctms_MonitoringVisitCreateDto"];
export type MonitoringVisitComplete =
  Schemas["Ctms_MonitoringVisitCompleteDto"];
export type MonitoringFindingCreate = Schemas["Ctms_FindingCreateDto"];
export type FindingCreate = MonitoringFindingCreate;
export type GeneratedVisitLetter = Schemas["Ctms_GeneratedLetterResponseDto"];
export type GeneratedLetterResponse = GeneratedVisitLetter;

export type SiteVisitFindingModel = Schemas["Ctms_SiteVisitFindingModel"];
export type SiteVisitLetterModel = Schemas["Ctms_SiteVisitLetterModel"];
export type VisitLetterCompilationResult =
  Schemas["Ctms_VisitLetterCompilationResultDto"];

export type DoaLog = Schemas["Ctms_DoaLogResponseDto"];
export type DoaLogResponse = DoaLog;
export type DelegationRecord = Schemas["Ctms_DelegationResponseDto"];
export type DelegationResponse = DelegationRecord;
export type DelegationTaskRequest = Schemas["Ctms_DelegationTaskRequest"];
export type RevokeDelegationRequest = Schemas["Ctms_RevokeDelegationRequest"];
export type DoaSignOffRequest = Schemas["Ctms_DoaSignOffRequest"];
export type DoaAuditHistoryItem = Schemas["Ctms_DoaAuditHistoryItemDto"];

export interface ListSiteMilestonesQuery {
  studyId?: string;
  siteId?: string;
  study_id?: string;
  site_id?: string;
}

export interface ListMonitoringVisitsQuery {
  studyId?: string;
  siteId?: string;
  craId?: string;
  study_id?: string;
  site_id?: string;
  cra_id?: string;
  status?: string;
}

export interface SignedMutationOptions {
  changeReason?: string;
  sigToken?: string;
}

async function fetchAuthenticatedPdf(
  pathSuffix: string,
  extraHeaders: Record<string, string> = {}
): Promise<Blob> {
  const { blob } = await requestGatewayStream(pathSuffix, "document.pdf", {
    method: "GET",
    headers: extraHeaders,
  });
  return blob;
}

export const ctmsApi = {
  /** Evaluates 6-facet startup greenlight readiness for a single site. */
  async evaluateSiteGreenlight(
    siteId: string,
    studyId: string,
    countryCode?: string
  ): Promise<SiteGreenlightGate> {
    const t = await loadCtmsTransport();
    return t.executeEvaluateSiteGreenlight(siteId, studyId, countryCode);
  },

  /** Certifies startup greenlight readiness for a single compliant site with Part 11 change reason. */
  async certifySiteGreenlight(
    siteId: string,
    studyId: string,
    changeReason: string,
    countryCode?: string,
    sigToken?: string
  ): Promise<SiteGreenlightGate> {
    const t = await loadCtmsTransport();
    return t.executeCertifySiteGreenlight(
      siteId,
      studyId,
      changeReason,
      countryCode,
      sigToken
    );
  },

  /** Lists 6-facet startup greenlight gates across caller-authorized sites in a country. */
  async getCountryGreenlightMatrix(
    studyId: string,
    countryCode: string
  ): Promise<SiteGreenlightGate[]> {
    const t = await loadCtmsTransport();
    return t.executeGetCountryGreenlightMatrix(studyId, countryCode);
  },

  /** Alias for `getCountryGreenlightMatrix` used by country startup consoles. */
  getCountryMatrix(
    studyId: string,
    countryCode: string
  ): Promise<SiteGreenlightGate[]> {
    return this.getCountryGreenlightMatrix(studyId, countryCode);
  },

  /** Batch-certifies selected 100% compliant sites in a country with a single Part 11 justification. */
  async batchCertifyCountrySites(
    payload: BatchCertifyRequest,
    changeReason: string,
    sigToken?: string
  ): Promise<BatchCertifyResponse> {
    const t = await loadCtmsTransport();
    return t.executeBatchCertifyCountrySites(payload, changeReason, sigToken);
  },

  /** Lists site milestones filtered by study and/or site within caller scope. */
  async listSiteMilestones(
    query: ListSiteMilestonesQuery = {}
  ): Promise<SiteMilestone[]> {
    const t = await loadCtmsTransport();
    return t.executeListSiteMilestones(query);
  },

  /** Creates a site milestone with a required Part 11 reason for change. */
  async createSiteMilestone(
    payload: SiteMilestoneCreate,
    changeReason?: string
  ): Promise<SiteMilestone> {
    const t = await loadCtmsTransport();
    return t.executeCreateSiteMilestone(payload, changeReason);
  },

  /** Updates a site milestone status or dates with a required Part 11 reason for change. */
  async updateSiteMilestone(
    milestoneId: string,
    payload: SiteMilestoneUpdate,
    changeReason?: string
  ): Promise<SiteMilestone> {
    const t = await loadCtmsTransport();
    return t.executeUpdateSiteMilestone(milestoneId, payload, changeReason);
  },

  /** Lists monitoring visits filtered by study, site, CRA, or status within caller scope. */
  async listMonitoringVisits(
    query: ListMonitoringVisitsQuery = {}
  ): Promise<MonitoringVisit[]> {
    const t = await loadCtmsTransport();
    return t.executeListMonitoringVisits(query);
  },

  /** Schedules a new monitoring visit. */
  async scheduleMonitoringVisit(
    payload: MonitoringVisitCreate,
    changeReason?: string
  ): Promise<MonitoringVisit> {
    const t = await loadCtmsTransport();
    return t.executeScheduleMonitoringVisit(payload, changeReason);
  },

  /** Completes a scheduled monitoring visit with actual date and clinical findings. */
  async completeMonitoringVisit(
    visitId: string,
    payload: MonitoringVisitComplete,
    changeReason?: string
  ): Promise<MonitoringVisit> {
    const t = await loadCtmsTransport();
    return t.executeCompleteMonitoringVisit(visitId, payload, changeReason);
  },

  /** Records supervisory Part 11 sign-off on a completed monitoring visit. */
  async signOffMonitoringVisit(
    visitId: string,
    changeReason: string,
    sigToken?: string
  ): Promise<MonitoringVisit> {
    const t = await loadCtmsTransport();
    return t.executeSignOffMonitoringVisit(visitId, changeReason, sigToken);
  },

  /** Lists generated confirmation and follow-up letters for a monitoring visit. */
  async listMonitoringVisitLetters(
    visitId: string
  ): Promise<GeneratedVisitLetter[]> {
    const t = await loadCtmsTransport();
    return t.executeListMonitoringVisitLetters(visitId);
  },

  /** Compiles a GxP PDF visit letter with Part 11 signature and eTMF filing (POST /api/v1/ctms/letters/compile). */
  async compileVisitLetter(
    templateName: string,
    payload: SiteVisitLetterModel,
    options: SignedMutationOptions = {}
  ): Promise<VisitLetterCompilationResult> {
    const t = await loadCtmsTransport();
    return t.executeCompileVisitLetter(templateName, payload, options);
  },

  /** Downloads a compiled GxP PDF visit letter with bearer authorization (GET /api/v1/ctms/letters/{letterId}/pdf). */
  downloadVisitLetterPdf(letterId: string): Promise<Blob> {
    return fetchAuthenticatedPdf(
      `/api/v1/ctms/letters/${encodeURIComponent(letterId)}/pdf`
    );
  },

  /** Fetches the active and historical Delegation of Authority (DoA) log for a site. */
  async getSiteDoaLog(siteId: string): Promise<DoaLog> {
    const t = await loadCtmsTransport();
    return t.executeGetSiteDoaLog(siteId);
  },

  /** Delegates trial duties to a site staff member pending Principal Investigator sign-off. */
  async delegateSiteTasks(
    payload: DelegationTaskRequest,
    changeReason?: string
  ): Promise<DelegationRecord> {
    const t = await loadCtmsTransport();
    return t.executeDelegateSiteTasks(payload, changeReason);
  },

  /** Revokes an active delegated trial duty with reason for change. */
  async revokeSiteTasks(
    payload: RevokeDelegationRequest,
    changeReason?: string
  ): Promise<DelegationRecord> {
    const t = await loadCtmsTransport();
    return t.executeRevokeSiteTasks(payload, changeReason);
  },

  /** Endorses a Delegation of Authority record with Principal Investigator sign-off. */
  async signOffDelegation(
    payload: DoaSignOffRequest,
    changeReason?: string,
    signatureToken?: string
  ): Promise<DelegationRecord> {
    const t = await loadCtmsTransport();
    return t.executeSignOffDelegation(payload, changeReason, signatureToken);
  },

  /** Exports the 21 CFR Part 11 signed Delegation of Authority PDF log for a site. */
  exportSiteDoaPdf(siteId: string, sigToken?: string): Promise<Blob> {
    return fetchAuthenticatedPdf(
      `/api/v1/ctms/doa/sites/${encodeURIComponent(siteId)}/export-pdf`,
      buildAuditHeaders({ sigToken })
    );
  },
};
