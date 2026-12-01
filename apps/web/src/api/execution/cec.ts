import { SIG_TOKEN_HEADER } from "ui";
import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/execution";

type Schemas = components["schemas"];

export type CecDossier = Schemas["Execution_CecDossier"];
export type ChairAdjudicateRequest =
  Schemas["Execution_ChairAdjudicateRequest"];
export type ChairAdjudicationResponse =
  Schemas["Execution_ChairAdjudicationResponse"];

const client = createOpenApiClient<paths>();

export const executionCecApi = {
  getCecDossierById(dossierId: string): Promise<CecDossier> {
    return unwrapResponse(
      client.GET("/api/v1/execution/cec/dossiers/{id}", {
        params: { path: { id: dossierId } },
      })
    );
  },

  chairAdjudicateDossier(
    dossierId: string,
    body: ChairAdjudicateRequest,
    sigToken: string
  ): Promise<ChairAdjudicationResponse> {
    return unwrapResponse(
      client.POST("/api/v1/execution/cec/dossiers/{id}/chair-adjudicate", {
        params: { path: { id: dossierId } },
        body,
        headers: {
          [SIG_TOKEN_HEADER]: sigToken,
        },
      })
    );
  },
};
