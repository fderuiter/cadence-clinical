import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "./client";
import type { components, paths } from "./generated/imaging";

type Schemas = components["schemas"];

export type ImagingBatchIngestionResult =
  Schemas["Imaging_BatchIngestionResult"];
export type ImagingDeidentificationCertificate =
  Schemas["Imaging_CertificateResponse"];
export type ImagingAdjudicationSession =
  Schemas["Imaging_ImagingAdjudicationSession"];
export type ImagingStudyEnvelope = Schemas["Imaging_ImagingStudyEnvelope"];

const imagingClient = createOpenApiClient<paths>();

export const imagingApi = {
  getStatus() {
    return unwrapResponse(imagingClient.GET("/api/v1/imaging/status"));
  },

  getStudyEnvelope(studyUid: string): Promise<ImagingStudyEnvelope> {
    return unwrapResponse(
      imagingClient.GET("/api/v1/imaging/studies/{studyUid}", {
        params: { path: { studyUid } },
      })
    );
  },

  getDeidentificationCertificate(
    certificateId: string
  ): Promise<ImagingDeidentificationCertificate> {
    return unwrapResponse(
      imagingClient.GET("/api/v1/imaging/certificates/{certificateId}", {
        params: { path: { certificateId } },
      })
    );
  },

  /**
   * Uploads a multipart DICOM study folder to `POST /api/v1/imaging/studies/batch`.
   * ASP.NET `IFormCollection` omits the multipart requestBody schema in OpenAPI, so the
   * payload travels through `requestGatewayJson` while binding the `Imaging_BatchIngestionResult`
   * contract from `generated/imaging.ts`.
   */
  batchIngestStudyFolder(
    formData: FormData
  ): Promise<ImagingBatchIngestionResult & Record<string, unknown>> {
    return requestGatewayJson<
      ImagingBatchIngestionResult & Record<string, unknown>
    >("/api/v1/imaging/studies/batch", {
      method: "POST",
      body: formData,
    });
  },
};
