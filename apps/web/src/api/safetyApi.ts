import { buildAuditHeaders } from "ui/transport";
import {
  createOpenApiClient,
  requestGatewayJson,
  requestGatewayStream,
  unwrapResponse,
} from "./client";
import type { components, paths } from "./generated/safety";

type Schemas = components["schemas"];

export type SafetyDsurCompileRequest = Schemas["Safety_DsurCompileRequest"];
export type SafetyDsurApproveRequest = Schemas["Safety_DsurApproveRequest"];
export type SafetyPeriodicReportRecord =
  Schemas["Safety_PeriodicSafetyReportRecord"];

export interface CompilePeriodicReportInput {
  reportType?: string;
  studyId: string;
  compoundName: string;
  periodStart: string;
  periodEnd: string;
  dibdAnniversary?: string;
  benefitRiskNarrative?: string;
  reasonForChange?: string;
}

export interface NormalizedPeriodicReportCompileResult extends Partial<SafetyPeriodicReportRecord> {
  id?: string;
  status?: string;
  snapshot_hash?: string;
  line_listings_count?: number;
  total_subject_exposure?: number;
}

const safetyClient = createOpenApiClient<paths>();

export const safetyApi = {
  listPeriodicReports(): Promise<SafetyPeriodicReportRecord[]> {
    return unwrapResponse(
      safetyClient.GET("/api/v1/safety/periodic-reports")
    ) as unknown as Promise<SafetyPeriodicReportRecord[]>;
  },

  getPeriodicReportById(id: string): Promise<SafetyPeriodicReportRecord> {
    return unwrapResponse(
      safetyClient.GET("/api/v1/safety/periodic-reports/{id}", {
        params: { path: { id } },
      })
    ) as unknown as Promise<SafetyPeriodicReportRecord>;
  },

  async compilePeriodicReport(
    input: CompilePeriodicReportInput
  ): Promise<NormalizedPeriodicReportCompileResult> {
    const body: SafetyDsurCompileRequest & Record<string, unknown> = {
      compoundName: input.compoundName,
      studyId: input.studyId,
      periodStart: input.periodStart,
      periodEnd: input.periodEnd,
      reasonForChange:
        input.reasonForChange ||
        input.benefitRiskNarrative ||
        "Compile periodic safety report",
      report_type: input.reportType,
      study_id: input.studyId,
      compound_name: input.compoundName,
      reporting_period_start: input.periodStart,
      reporting_period_end: input.periodEnd,
      dibd_anniversary: input.dibdAnniversary,
      benefit_risk_narrative: input.benefitRiskNarrative,
    };

    const raw = (await unwrapResponse(
      safetyClient.POST("/api/v1/safety/periodic-reports/compile", {
        body,
      })
    )) as Record<string, unknown> | undefined;

    const record = raw ?? {};
    const totalSaes =
      typeof record.line_listings_count === "number"
        ? record.line_listings_count
        : typeof record.totalSaes === "number"
          ? record.totalSaes
          : undefined;
    return {
      ...(record as Partial<SafetyPeriodicReportRecord>),
      id:
        typeof record.id === "string"
          ? record.id
          : typeof record.report_id === "string"
            ? record.report_id
            : undefined,
      status: typeof record.status === "string" ? record.status : undefined,
      snapshot_hash:
        typeof record.snapshot_hash === "string"
          ? record.snapshot_hash
          : typeof record.snapshotHash === "string"
            ? record.snapshotHash
            : "",
      line_listings_count: totalSaes,
      total_subject_exposure:
        typeof record.total_subject_exposure === "number"
          ? record.total_subject_exposure
          : undefined,
    };
  },

  approvePeriodicReport(
    id: string,
    body: SafetyDsurApproveRequest,
    changeReason: string,
    sigToken: string
  ): Promise<SafetyPeriodicReportRecord> {
    return unwrapResponse(
      safetyClient.POST("/api/v1/safety/periodic-reports/{id}/approve", {
        params: { path: { id } },
        body,
        headers: buildAuditHeaders({ changeReason, sigToken }),
      })
    );
  },

  calculateExposure(payload: {
    study_id: string;
    reporting_period_start: string;
    reporting_period_end: string;
  }): Promise<{ metrics?: Record<string, any> }> {
    return requestGatewayJson<{ metrics?: Record<string, any> }>(
      "/api/v1/safety/exposure/calculate",
      {
        method: "POST",
        body: payload,
      }
    );
  },

  signPeriodicReportQppv(
    reportId: string,
    payload: {
      user_id: string;
      role: string;
      meaning_of_signature: string;
      signature_secret: string;
      comments?: string;
    }
  ): Promise<{ qppv_manifest?: Record<string, unknown> }> {
    return requestGatewayJson<{ qppv_manifest?: Record<string, unknown> }>(
      `/api/v1/safety/periodic-reports/${encodeURIComponent(reportId)}/qppv-sign`,
      {
        method: "POST",
        body: payload,
      }
    );
  },

  async exportPeriodicReport(
    reportId: string,
    format: "xml" | "html" | "json"
  ): Promise<Blob> {
    const endpoint =
      format === "xml"
        ? `/api/v1/safety/periodic-reports/${encodeURIComponent(reportId)}/xml`
        : `/api/v1/safety/periodic-reports/${encodeURIComponent(reportId)}/export?format=${encodeURIComponent(format)}`;
    const { blob } = await requestGatewayStream(
      endpoint,
      `${reportId}.${format}`,
      { method: "GET" }
    );
    return blob;
  },

  evaluateSafetyRules(
    payload: Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return requestGatewayJson<Record<string, unknown>>(
      "/api/v1/safety/rules/evaluate",
      {
        method: "POST",
        body: payload,
      }
    );
  },
};
