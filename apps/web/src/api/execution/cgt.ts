import { buildAuditHeaders } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/allocate";

type Schemas = components["schemas"];

type LegacyCodeInput<T extends Record<string, unknown>> = Omit<
  T,
  | "study_code"
  | "site_code"
  | "subject_code"
  | "collection_site_code"
  | "expected_subject_code"
> & {
  study_code?: string;
  study_id?: string | null;
  site_code?: string;
  site_id?: string | null;
  subject_code?: string;
  subject_id?: string | null;
  collection_site_code?: string;
  collection_site_id?: string | null;
  expected_subject_code?: string | null;
  expected_subject_id?: string | null;
};

function mapCgtCodes<T>(input: Record<string, unknown>): T {
  return input as T;
}

export type CgtApheresisCreateRequest = LegacyCodeInput<
  Schemas["Platform_CgtApheresisCreateRequest"]
>;
export type CgtBarcodeVerifyRequest = LegacyCodeInput<
  Schemas["Platform_CgtBarcodeVerifyRequest"]
>;
export type CgtBedsideVerificationRequest = LegacyCodeInput<
  Schemas["Platform_CgtBedsideVerificationRequest"]
>;
export type CgtDestructionCertificateCreateRequest = LegacyCodeInput<
  Schemas["Platform_CgtDestructionCertificateCreateRequest"]
>;
export type CgtInfusionExecuteRequest = LegacyCodeInput<
  Schemas["Platform_CgtInfusionExecuteRequest"]
>;
export type CgtManufacturingBindRequest = LegacyCodeInput<
  Schemas["Platform_CgtManufacturingBindRequest"]
>;
export type CgtMilestoneCreateRequest = LegacyCodeInput<
  Schemas["Platform_CgtMilestoneCreateRequest"]
>;

const client = createOpenApiClient<paths>();

export const executionCgtApi = {
  getChainOfCustody(
    studyId: string,
    subjectId: string
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.GET(
        "/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}",
        {
          params: { path: { studyId, subjectId } },
        }
      )
    ) as unknown as Promise<Record<string, any>>;
  },

  verifyBarcode(body: CgtBarcodeVerifyRequest): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/cgt/verify-barcode", {
        body: mapCgtCodes<Schemas["Platform_CgtBarcodeVerifyRequest"]>(
          body as Record<string, unknown>
        ),
      })
    ) as unknown as Promise<Record<string, any>>;
  },

  recordApheresis(
    body: CgtApheresisCreateRequest & Record<string, unknown>,
    changeReason = "Initial apheresis cellular harvest",
    justification = "Initial apheresis harvest"
  ): Promise<Record<string, any>> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/cgt/apheresis", {
        body: mapCgtCodes<Schemas["Platform_CgtApheresisCreateRequest"]>(
          body as Record<string, unknown>
        ),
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
      client.POST("/api/v1/allocate/rtsm/cgt/bedside-verify", {
        body: mapCgtCodes<Schemas["Platform_CgtBedsideVerificationRequest"]>(
          body as Record<string, unknown>
        ),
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
      client.POST("/api/v1/allocate/rtsm/cgt/destruction-certificate", {
        body: mapCgtCodes<
          Schemas["Platform_CgtDestructionCertificateCreateRequest"]
        >({
          quantity_destroyed:
            body.quantity_destroyed ??
            (body.vial_identifiers.length || body.kit_numbers.length || 1),
          ...body,
        }),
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
      client.POST("/api/v1/allocate/rtsm/cgt/milestone", {
        body: mapCgtCodes<Schemas["Platform_CgtMilestoneCreateRequest"]>(
          body as Record<string, unknown>
        ),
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
      client.POST("/api/v1/allocate/rtsm/cgt/manufacturing-bind", {
        body: mapCgtCodes<Schemas["Platform_CgtManufacturingBindRequest"]>(
          body as Record<string, unknown>
        ),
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
      client.POST("/api/v1/allocate/rtsm/cgt/infuse", {
        body: mapCgtCodes<Schemas["Platform_CgtInfusionExecuteRequest"]>({
          adverse_event_observed: false,
          ...body,
        }),
        headers: {
          ...buildAuditHeaders({ changeReason }),
          "x-change-justification": justification,
        },
      })
    ) as unknown as Promise<Record<string, any>>;
  },
};
