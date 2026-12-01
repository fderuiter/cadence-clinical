import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "./client";
import type { paths } from "./generated/quality";

const qualityClient = createOpenApiClient<paths>();

export interface RactRiskFactorPayload {
  study_id?: string;
  category?: string;
  risk_topic: string;
  risk_description: string;
  probability_score: number;
  impact_score: number;
  detectability_score: number;
  mitigation_strategy: string;
  linked_kri_code: string | null;
}

export interface CompileCsmDossierPayload {
  study_id: string;
  dossier_name?: string;
  signer_name: string;
  signer_role: string;
  signature_meaning: string;
}

export const qualityApi = {
  getStatus() {
    return unwrapResponse(qualityClient.GET("/api/v1/quality/status"));
  },

  listRactFactors<T = unknown>(studyId: string): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/quality/rbqm/ract/factors?study_id=${encodeURIComponent(studyId)}`
    );
  },

  listKriDefinitions<T = unknown>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/quality/rbqm/kris");
  },

  listSiteRiskProfiles<T = unknown>(studyId: string): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/quality/rbqm/site-risk-profiles?study_id=${encodeURIComponent(studyId)}`
    );
  },

  seedDefaultRactFactors<T = unknown>(
    studyId: string,
    changeReason = "Seed standard TransCelerate defaults"
  ): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/quality/rbqm/ract/seed-default?study_id=${encodeURIComponent(studyId)}`,
      {
        method: "POST",
        changeReason,
      }
    );
  },

  computeSiteRiskProfiles<T = unknown>(
    studyId: string,
    changeReason = "Batch Site Risk Index calculation"
  ): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/quality/rbqm/site-risk-profiles/compute?study_id=${encodeURIComponent(studyId)}`,
      {
        method: "POST",
        changeReason,
      }
    );
  },

  createRactFactor<T = unknown>(
    payload: RactRiskFactorPayload,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/quality/rbqm/ract/factors", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  updateRactFactor<T = unknown>(
    factorId: string,
    payload: RactRiskFactorPayload,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/quality/rbqm/ract/factors/${encodeURIComponent(factorId)}`,
      {
        method: "PUT",
        body: payload,
        changeReason,
      }
    );
  },

  deleteRactFactor(
    factorId: string,
    changeReason = "Decommission risk factor from matrix"
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/quality/rbqm/ract/factors/${encodeURIComponent(factorId)}`,
      {
        method: "DELETE",
        changeReason,
      }
    );
  },

  compileCsmDossier<T = unknown>(
    payload: CompileCsmDossierPayload,
    changeReason = "Compile 1-Click Centralized Monitoring Inspection Dossier"
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/quality/rbqm/csm/dossiers/compile", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },
};
