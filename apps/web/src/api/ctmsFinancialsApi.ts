import { buildAuditHeaders } from "ui/transport";
import { requestGatewayJson } from "./client";

function buildQuerySuffix(
  params?: Record<string, string | number | boolean | null | undefined>
): string {
  if (!params) return "";
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && String(value) !== "") {
      search.append(key, String(value));
    }
  }
  const encoded = search.toString();
  return encoded ? `?${encoded}` : "";
}

export const ctmsFinancialsApi = {
  listWorkload<T = Record<string, unknown>>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/ctms/cra-allocations/workload");
  },

  reallocateCraWorkload(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson("/api/v1/ctms/cra-allocations", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  listRecruitment<T = Record<string, unknown>>(params: {
    site_id: string;
    study_id: string;
  }): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/ctms/recruitment${buildQuerySuffix(params)}`
    );
  },

  logRecruitmentUpdate(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson("/api/v1/ctms/recruitment", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  listGrants<T = Record<string, unknown>>(params: {
    study_id: string;
    site_id: string;
  }): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/ctms/grants${buildQuerySuffix(params)}`
    );
  },

  listFinancialTemplates<T = Record<string, unknown>>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/ctms/financials/templates");
  },

  createFinancialTemplate(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson("/api/v1/ctms/financials/templates", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  applyGrantTemplate(
    grantId: string,
    templateId: string,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/ctms/financials/grants/${encodeURIComponent(grantId)}/apply-template`,
      {
        method: "POST",
        body: { template_id: templateId },
        changeReason,
      }
    );
  },

  listBudgetAdjustments<T = Record<string, unknown>>(params: {
    study_id: string;
  }): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/ctms/financials/adjustments${buildQuerySuffix(params)}`
    );
  },

  createBudgetAdjustment(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson("/api/v1/ctms/financials/adjustments", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  approveBudgetAdjustment(
    adjustmentId: string,
    changeReason: string,
    sigToken: string
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/ctms/financials/adjustments/${encodeURIComponent(adjustmentId)}/approve`,
      {
        method: "POST",
        body: {},
        headers: buildAuditHeaders({ changeReason, sigToken }),
      }
    );
  },

  listExchangeRates<T = Record<string, unknown>>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/ctms/financials/exchange-rates");
  },

  listProcedureGrids<T = Record<string, unknown>>(params: {
    grant_id: string;
    version_index?: number;
  }): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/ctms/financials/procedure-grids${buildQuerySuffix(params)}`
    );
  },

  createProcedureGridItem(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson("/api/v1/ctms/financials/procedure-grids", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  listGrantAmendments<T = Record<string, unknown>>(
    grantId: string
  ): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/ctms/financials/grants/${encodeURIComponent(grantId)}/amendments`
    );
  },

  executeGrantAmendment(
    grantId: string,
    payload: Record<string, unknown>,
    changeReason: string,
    sigToken: string
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/ctms/financials/grants/${encodeURIComponent(grantId)}/amend`,
      {
        method: "POST",
        body: payload,
        headers: buildAuditHeaders({ changeReason, sigToken }),
      }
    );
  },

  calculateGrantVisitPayables<T = Record<string, unknown>>(
    grantId: string,
    params: {
      visit_name: string;
      currency: string;
      target_currency: string;
      version_index?: number;
    }
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/ctms/financials/grants/${encodeURIComponent(grantId)}/calculate-visit${buildQuerySuffix(params)}`
    );
  },
};
