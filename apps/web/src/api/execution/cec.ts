import { SIG_TOKEN_HEADER } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/vigil";

type Schemas = components["schemas"];

export interface CecDossier {
  event_id?: string;
  study_id?: string;
  subject_id?: string;
  masked_subject_id?: string;
  site_id?: null | string;
  masked_site_id?: null | string;
  candidate_event_type?: string;
  reported_term?: string;
  reported_onset_date?: string;
  workflow_status?: string;
  is_discordant?: boolean;
  discordance_reasons?: string[];
  final_consensus_classification?: null | string;
  final_consensus_subtype?: null | string;
  final_adjudicated_onset_date?: null | string;
  adjudication_rationale?: null | string;
  reader1_status?: string;
  reader2_status?: string;
  signature_manifest?: null | Record<string, unknown>;
  finalized_at?: null | string;
  id?: null | string;
  created_at?: string;
  created_by?: string;
  reason_for_change?: string;
  version_index?: number | string;
}

export interface ChairAdjudicateRequest {
  final_classification: string;
  final_subtype: null | string;
  final_adjudicated_onset_date: string;
  binding_reader: null | string;
  criteria_confirmed?: null | string[];
  adjudication_rationale: string;
  signature_token?: null | string;
  signer_name?: null | string;
  password?: null | string;
  signature_meaning?: null | string;
}

export interface ChairAdjudicationResponse {
  determination_id: string;
  dossier_id: string;
  chair_id: string;
  chair_name: string;
  final_classification: string;
  final_subtype: null | string;
  final_adjudicated_onset_date: string;
  binding_reader: string;
  criteria_confirmed: string[];
  adjudication_rationale: string;
  electronic_signature: Record<string, unknown>;
  finalized_at: string;
}

const client = createOpenApiClient<paths>();

export const executionCecApi = {
  getCecDossierById(dossierId: string): Promise<CecDossier> {
    return unwrapResponse(
      client.GET("/api/v1/vigil/cec/dossiers/{id}", {
        params: { path: { id: dossierId } },
      })
    ) as unknown as Promise<CecDossier>;
  },

  chairAdjudicateDossier(
    dossierId: string,
    body: ChairAdjudicateRequest,
    sigToken: string
  ): Promise<ChairAdjudicationResponse> {
    return unwrapResponse(
      client.POST("/api/v1/vigil/cec/dossiers/{id}/chair-adjudicate", {
        params: { path: { id: dossierId } },
        body: body as unknown as Schemas["Platform_ChairAdjudication"],
        headers: {
          [SIG_TOKEN_HEADER]: sigToken,
        },
      })
    ) as unknown as Promise<ChairAdjudicationResponse>;
  },
};
