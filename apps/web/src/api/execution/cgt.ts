import { buildAuditHeaders } from "ui";
import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/execution";

type Schemas = components["schemas"];

export type CgtApheresisCreateRequest =
  Schemas["Execution_CgtApheresisCreateRequest"];
export type CgtBarcodeVerifyRequest =
  Schemas["Execution_CgtBarcodeVerifyRequest"];
export type CgtBedsideVerificationRequest =
  Schemas["Execution_CgtBedsideVerificationRequest"];
export type CgtDestructionCertificateCreateRequest =
  Schemas["Execution_CgtDestructionCertificateCreateRequest"];
export type CgtInfusionExecuteRequest =
  Schemas["Execution_CgtInfusionExecuteRequest"];
export type CgtManufacturingBindRequest =
  Schemas["Execution_CgtManufacturingBindRequest"];
export type CgtMilestoneCreateRequest =
  Schemas["Execution_CgtMilestoneCreateRequest"];

const client = createOpenApiClient<paths>();

export const executionCgtApi = {
  getChainOfCustody(
    studyId: string,
    subjectId: string
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.GET(
        "/api/v1/execution/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}",
        {
          params: { path: { studyId, subjectId } },
        }
      )
    ) as unknown as Promise<Record<string, any>>;
  },

  verifyBarcode(body: CgtBarcodeVerifyRequest): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/verify-barcode", {
        body,
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  recordApheresis(
    body: CgtApheresisCreateRequest & Record<string, unknown>,
    changeReason = "Initial apheresis cellular harvest",
    justification = "Initial apheresis harvest"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/apheresis", {
        body,
        headers: {
          ...buildAuditHeaders({ changeReason }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  verifyBedside(
    body: CgtBedsideVerificationRequest,
    sigToken: string,
    changeReason = "Bedside two-person electronic verification",
    justification = "Bedside dual verification"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/bedside-verify", {
        body,
        headers: {
          ...buildAuditHeaders({ changeReason, sigToken }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  createDestructionCertificate(
    body: Omit<CgtDestructionCertificateCreateRequest, "quantity_destroyed"> & {
      quantity_destroyed?: number | string;
    } & Record<string, unknown>,
    sigToken: string,
    changeReason = "Investigational cell product destruction",
    justification = "Product destruction"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/destruction-certificate", {
        body: {
          quantity_destroyed:
            body.quantity_destroyed ??
            (body.vial_identifiers.length || body.kit_numbers.length || 1),
          ...body,
        },
        headers: {
          ...buildAuditHeaders({ changeReason, sigToken }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  recordMilestone(
    body: CgtMilestoneCreateRequest,
    changeReason: string,
    justification: string
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/milestone", {
        body,
        headers: {
          ...buildAuditHeaders({ changeReason }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  bindManufacturingBatch(
    body: CgtManufacturingBindRequest & Record<string, unknown>,
    changeReason = "Bind manufacturing batch to chain of custody",
    justification = "Bind manufacturing batch"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/manufacturing-bind", {
        body,
        headers: {
          ...buildAuditHeaders({ changeReason }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  executeInfusion(
    body: Omit<CgtInfusionExecuteRequest, "adverse_event_observed"> & {
      adverse_event_observed?: boolean;
    },
    changeReason = "Administer cellular infusion",
    justification = "Administer infusion"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/execution/rtsm/cgt/infuse", {
        body: {
          adverse_event_observed: false,
          ...body,
        },
        headers: {
          ...buildAuditHeaders({ changeReason }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },
};
