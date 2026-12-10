/**
 * Generated from docs/openapi/etmf_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/healthz": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** eTMF operations health probe. */
    get: operations["EtmfHealthCheck"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns eTMF operational status. */
    get: operations["EtmfStatus"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/intelligence/classify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_ClassifyRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/intelligence/stage-qc": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_StageDocumentQCRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/intelligence/qc-queue": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          study_id?: string;
          site_id?: string;
        };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/intelligence/qc-review/{doc_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          doc_id: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_CraqcReviewRequest"];
        };
      };
      responses: {
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/problem+json": components["schemas"]["Etmf_ProblemDetails"];
          };
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          study_id?: string;
          zone?: number | string;
          site_id?: string;
          artifact_code?: string;
          section?: string;
        };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Etmf_TmfDocumentSummaryDto"][];
          };
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents/{document_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          document_id: string;
        };
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Etmf_TmfDocumentDetailDto"];
          };
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents/{document_id}/content": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          document_id: string;
        };
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents/{document_id}/submit-qc": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          document_id: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_SubmitDocumentForQcRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents/{document_id}/taxonomy": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          document_id: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_UpdateDocumentTaxonomyRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    trace?: never;
  };
  "/api/v1/etmf/documents/{document_id}/sign-off": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          document_id: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_SignDocumentRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Etmf_TmfDocumentDetailDto"];
          };
        };
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/problem+json": components["schemas"]["Etmf_ProblemDetails"];
          };
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/completeness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          study_id?: string;
          milestone?: string;
          site_id?: string;
        };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Etmf_EtmfCompletenessResponse"];
          };
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/ingest": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_IngestDocumentRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/taxonomy": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          version?: string;
        };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/documents/export": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Etmf_ExportDocumentsRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/export-jobs/{job_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          job_id: string;
        };
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/export-jobs/{job_id}/download": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          job_id: string;
        };
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/etmf/export-jobs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          study_id?: string;
        };
        header?: never;
        path?: never;
        cookie?: never;
      };
      requestBody?: never;
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content?: never;
        };
      };
    };
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
}
export type webhooks = Record<string, never>;
export interface components {
  schemas: {
    Etmf_AnonymousTypeOfstringAndstring: {
      status: null | string;
      service: null | string;
    };
    Etmf_ClassifyRequest: {
      filename: string;
      content?: null | string;
      /** @default application/pdf */
      mimeType: null | string;
      contentHint?: null | string;
      /** @default v3.2.0-complete */
      taxonomyVersion: null | string;
    };
    Etmf_CraqcReviewRequest: {
      decision: string;
      reasonForChange: string;
      overrideArtifactCode?: null | string;
      discrepancyComment?: null | string;
    };
    Etmf_EtmfArtifactCompletenessDetailDto: {
      artifact_type: string;
      artifact_code: null | string;
      scope: string;
      status: string;
      document_id: null | string;
      /** Format: int64 */
      version_index: null | number | string;
    };
    Etmf_EtmfCompletenessResponse: {
      study_code: string;
      site_code: null | string;
      milestone: string;
      is_complete: boolean;
      scope: string;
      /** Format: int32 */
      expected_count: number | string;
      /** Format: int32 */
      present_count: number | string;
      /** Format: double */
      completeness_percentage: number | string;
      present_artifacts: string[];
      missing_artifacts: string[];
      per_artifact_detail: components["schemas"]["Etmf_EtmfArtifactCompletenessDetailDto"][];
    };
    Etmf_ExportDocumentsRequest: {
      study_id?: null | string;
      document_ids?: null | string[];
      /** Format: int32 */
      zone?: null | number | string;
      section?: null | string;
      artifact_code?: null | string;
      /** @default false */
      is_full_binder: boolean;
    };
    Etmf_IngestDocumentRequest: {
      filename: string;
      content: null | string;
      studyId: null | string;
      siteId: null | string;
      mimeType: null | string;
      /** Format: int32 */
      zone: number | string;
      section: null | string;
      artifactCode: null | string;
      artifactType: null | string;
      taxonomyVersion: null | string;
      reasonForChange: null | string;
      contentBase64?: null | string;
    };
    Etmf_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Etmf_SignDocumentRequest: {
      signing_reason: string;
    };
    Etmf_StageDocumentQCRequest: {
      content: null | string;
      filename: string;
      studyId: string;
      siteId?: null | string;
      /** @default application/pdf */
      mimeType: null | string;
      artifactHint?: null | string;
      /** @default v3.2.0-complete */
      taxonomyVersion: null | string;
      /** @default Batch upload AI auto-classification staging for CRA QC */
      reasonForChange: string;
      assignedCra?: null | string;
      contentBase64?: null | string;
    };
    Etmf_SubmitDocumentForQcRequest: {
      reasonForChange?: null | string;
      assignedCra?: null | string;
    };
    Etmf_TmfDocumentDetailDto: {
      id: string;
      studyCode: string;
      siteCode: null | string;
      /** Format: int32 */
      zone: number | string;
      section: string;
      artifactCode: string;
      artifactType: string;
      filename: string;
      mimeType: string;
      status: string;
      approvalStatus: string;
      taxonomyVersion: string;
      /** Format: int64 */
      versionIndex: number | string;
      /** Format: date-time */
      createdAt: string;
      createdBy: string;
      reasonForChange: string;
      signer: null | string;
      /** Format: date-time */
      signingTimestamp: null | string;
      isRedacted: boolean;
      documentOwnerId: null | string;
      protocolVersionTag: null | string;
      /** Format: int32 */
      protocolVersionIndex: null | number | string;
      protocolVersionStatus: null | string;
      documentType: null | string;
      /** Format: date-time */
      issueDate: null | string;
      /** Format: date-time */
      expirationDate: null | string;
      correlationKey: null | string;
      contentChecksum: null | string;
      sourceSystem: null | string;
      syncStatus: null | string;
      objectKey: null | string;
      metadataJson: null | string;
      signatureManifestation: null | string;
      redactionManifestJson: null | string;
      redactionSourceId: null | string;
      idempotencyKey: null | string;
    };
    Etmf_TmfDocumentSummaryDto: {
      id: string;
      studyCode: string;
      siteCode: null | string;
      /** Format: int32 */
      zone: number | string;
      section: string;
      artifactCode: string;
      artifactType: string;
      filename: string;
      mimeType: string;
      status: string;
      approvalStatus: string;
      taxonomyVersion: string;
      /** Format: int64 */
      versionIndex: number | string;
      /** Format: date-time */
      createdAt: string;
      createdBy: string;
      reasonForChange: string;
      signer: null | string;
      /** Format: date-time */
      signingTimestamp: null | string;
      isRedacted: boolean;
      documentOwnerId: null | string;
      protocolVersionTag: null | string;
      /** Format: int32 */
      protocolVersionIndex: null | number | string;
      protocolVersionStatus: null | string;
      documentType: null | string;
      /** Format: date-time */
      issueDate: null | string;
      /** Format: date-time */
      expirationDate: null | string;
      correlationKey: null | string;
      contentChecksum: null | string;
      sourceSystem: null | string;
      syncStatus: null | string;
      objectKey: null | string;
    };
    Etmf_UpdateDocumentTaxonomyRequest: {
      /** Format: int32 */
      zone?: null | number | string;
      section?: null | string;
      artifactCode?: null | string;
      artifactType?: null | string;
      reasonForChange?: null | string;
    };
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  EtmfHealthCheck: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Etmf_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  EtmfStatus: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Etmf_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
}
