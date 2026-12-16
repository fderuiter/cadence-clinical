import { encodeChangeReason } from "../changeReason";
import { createOpenApiClient, unwrapResponse } from "../client";
import type {
  components as AllocateComponents,
  paths as AllocatePaths,
} from "../generated/allocate";
import type {
  components as AtlasComponents,
  paths as AtlasPaths,
} from "../generated/atlas";
import type {
  components as BeaconComponents,
  paths as BeaconPaths,
} from "../generated/beacon";

type paths = AllocatePaths & AtlasPaths & BeaconPaths;
type Schemas = AllocateComponents["schemas"] &
  AtlasComponents["schemas"] &
  BeaconComponents["schemas"];

export interface Subject {
  id: string;
  subject_id: string;
  study_id: string;
  site_id: null | string;
  status: string;
  active_protocol_version: null | string;
  encrypted_demographics: null | string;
  enrollment_ref?: null | string;
}
export type ComplianceStatus = Schemas["Platform_ComplianceStatusResponse"];
export type OperationEnvelope =
  Schemas["Platform_AtlasOperationEnvelopeResponse"];
type LegacyCodeInput<T extends Record<string, unknown>> = Omit<
  T,
  "study_code" | "site_code" | "subject_code" | "collection_site_code"
> & {
  study_code?: string;
  study_id?: string;
  site_code?: string;
  site_id?: string;
  subject_code?: string;
  subject_id?: string;
  collection_site_code?: string;
  collection_site_id?: string;
};

function mapAllocateCodes<T>(input: Record<string, unknown>): T {
  const mapped: Record<string, unknown> = { ...input };
  if (mapped.study_code === undefined && mapped.study_id !== undefined) {
    mapped.study_code = mapped.study_id;
  }
  if (mapped.site_code === undefined && mapped.site_id !== undefined) {
    mapped.site_code = mapped.site_id;
  }
  if (mapped.subject_code === undefined && mapped.subject_id !== undefined) {
    mapped.subject_code = mapped.subject_id;
  }
  if (
    mapped.collection_site_code === undefined &&
    mapped.collection_site_id !== undefined
  ) {
    mapped.collection_site_code = mapped.collection_site_id;
  }
  return mapped as T;
}

function normalizeScheme(
  scheme: Schemas["Platform_RandomizationSchemeResponse"]
): RandomizationScheme {
  return {
    ...scheme,
    study_id: scheme.study_code,
  };
}

export type RandomizationScheme =
  Schemas["Platform_RandomizationSchemeResponse"] & { study_id?: string };
export type RandomizationSchemeDraftRequest = LegacyCodeInput<
  Schemas["Platform_RandomizationSchemeDraftRequest"]
>;
export type RandomizeSubjectRequest =
  Schemas["Platform_RandomizeSubjectRequest"];
export type RandomizationResponse = Schemas["Platform_RandomizationResponse"];
export interface ProtocolVersionPayload {
  study_id: string;
  version_tag: string;
  version_index: number | string;
}
export type SubjectConsentRequest = Schemas["Platform_SubjectConsentRequest"];
export interface SubjectConsentResponse {
  id: string;
  subject_id: string;
  study_id: string;
  version_tag: string;
  version_index: number | string;
  icf_signed: boolean;
  icf_signed_date: null | string;
  requires_reconsent: boolean;
  is_paper_override: boolean;
  version: number | string;
}
export type IpKitBatchReconciliationRequest = LegacyCodeInput<
  Schemas["Platform_IpKitBatchReconciliationRequest"]
>;
export type IpKitItemReconcileRequest =
  Schemas["Platform_IpKitItemReconcileRequest"];
export type IpKitScanValidateRequest = LegacyCodeInput<
  Schemas["Platform_IpKitScanValidateRequest"]
>;
export type IpKitSeedItem = Schemas["Platform_IpKitSeedItem"];
export type SeedInventoryRequest = LegacyCodeInput<
  Schemas["Platform_SeedInventoryRequest"]
>;
export type CgtApheresisCreateRequest = LegacyCodeInput<
  Schemas["Platform_CgtApheresisCreateRequest"]
>;
export type CgtMilestoneCreateRequest = LegacyCodeInput<
  Schemas["Platform_CgtMilestoneCreateRequest"]
>;

export interface SiteIpKitInventoryItem {
  id?: string;
  study_id: string;
  site_id: string;
  kit_number: string;
  lot_number: string;
  status: string;
  expiration_date?: string | null;
  residual_volume_ml?: number | null;
  residual_volume_percentage?: number | null;
  treatment_arm?: string | null;
}

export interface IpKitScanValidationResult {
  kit_number: string;
  study_id: string;
  site_id: string;
  found_in_inventory: boolean;
  expected_lot_number?: string | null;
  scanned_lot_number?: string | null;
  lot_mismatch_detected: boolean;
  current_status?: string | null;
  recommended_disposition?: string | null;
  warning?: string | null;
}

export interface IpKitReconciliationCertificate {
  certificate_id: string;
  study_id: string;
  site_id: string;
  processed_by?: string | null;
  processed_at?: string | null;
  total_kits_reconciled?: number;
  quarantined_count?: number;
  returned_to_site_count?: number;
  returned_to_depot_count?: number;
  lot_mismatch_count?: number;
  notes?: string | null;
  payload_hash?: string | null;
  items?: Array<Record<string, unknown>>;
}

export interface CgtChainOfCustodyTrace {
  chain_of_custody_id?: string;
  id?: string;
  study_id: string;
  subject_id: string;
  din?: string | null;
  batch_id?: string | null;
  collection_site_id?: string | null;
  current_stage?: string | null;
  status?: string | null;
  milestones?: Array<{
    id?: string;
    stage: string;
    milestone_type: string;
    timestamp?: string | null;
    location_name?: string | null;
    temperature_celsius?: number | null;
    seal_intact?: boolean;
    custodian_name?: string | null;
    tracking_number?: string | null;
    notes?: string | null;
  }>;
}

export interface AddSubjectPayload {
  studyId: string;
  subjectCode: string;
  siteId?: string;
  reason: string;
}

const client = createOpenApiClient<paths>();

/**
 * Route-only RTSM, IP supply accountability, CGT chain-of-custody, consent, and site-activation
 * endpoints for the Platform host. Loaded on demand by `executionApi` so cold-boot shell chunks
 * only ship participant directory reads.
 */
export const executionRtsmApi = {
  addSubject({
    studyId,
    subjectCode,
    siteId,
    reason,
  }: AddSubjectPayload): Promise<Subject> {
    return unwrapResponse(
      client.POST("/api/v1/beacon/subjects", {
        body: {
          subject_id: subjectCode,
          study_id: studyId,
          site_id: siteId || null,
          demographics: null,
        } as Schemas["Platform_SubjectCreateRequest"],
        headers: { "X-Change-Reason": encodeChangeReason(reason) },
      })
    ) as unknown as Promise<Subject>;
  },

  changeSubjectState(
    subjectId: string,
    state: string,
    reason: string,
    sigToken?: string
  ): Promise<Subject> {
    const headers: Record<string, string> = {
      "X-Change-Reason": encodeChangeReason(reason),
    };
    if (sigToken) {
      headers["X-Sig-Token"] = sigToken;
    }
    return unwrapResponse(
      client.PATCH("/api/v1/beacon/subjects/{subjectId}/state", {
        params: { path: { subjectId } },
        body: { status: state, state: null },
        headers,
      })
    ) as unknown as Promise<Subject>;
  },

  assignSubjectSite(
    subjectId: string,
    siteId: string,
    reason: string
  ): Promise<Subject> {
    return unwrapResponse(
      client.PATCH("/api/v1/beacon/subjects/{subjectId}/site", {
        params: { path: { subjectId } },
        body: { site_id: siteId },
        headers: { "X-Change-Reason": encodeChangeReason(reason) },
      })
    ) as unknown as Promise<Subject>;
  },

  getSiteComplianceStatus(
    siteId: string,
    studyId: string,
    milestone?: string
  ): Promise<ComplianceStatus> {
    return unwrapResponse(
      client.GET("/api/v1/atlas/sites/{siteId}/compliance-status", {
        params: {
          path: { siteId },
          query: { study_id: studyId, milestone },
        },
      })
    );
  },

  activateSite(
    siteId: string,
    studyId: string,
    changeReason: string
  ): Promise<OperationEnvelope> {
    return unwrapResponse(
      client.POST("/api/v1/atlas/sites/{siteId}/activate", {
        params: { path: { siteId } },
        body: { study_id: studyId },
        headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
      })
    );
  },

  reconcileIpKitBatch(
    payload: IpKitBatchReconciliationRequest & Record<string, unknown>,
    sigToken?: string
  ): Promise<{ certificate?: IpKitReconciliationCertificate }> {
    const headers: Record<string, string> = {
      "X-Change-Reason": encodeChangeReason(payload.reason_for_change),
    };
    if (sigToken) {
      headers["X-Sig-Token"] = sigToken;
    }
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/kits/reconcile-batch", {
        body: mapAllocateCodes<
          Schemas["Platform_IpKitBatchReconciliationRequest"]
        >(payload as Record<string, unknown>),
        headers,
      })
    ) as unknown as Promise<{ certificate?: IpKitReconciliationCertificate }>;
  },

  getSiteIpKitInventory(
    studyId: string,
    siteId: string
  ): Promise<SiteIpKitInventoryItem[]> {
    return unwrapResponse(
      client.GET("/api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}", {
        params: { path: { studyId, siteId } },
      })
    ) as unknown as Promise<SiteIpKitInventoryItem[]>;
  },

  seedSiteIpKitInventory(
    payload: SeedInventoryRequest,
    changeReason: string
  ): Promise<unknown> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/kits/seed-inventory", {
        body: mapAllocateCodes<Schemas["Platform_SeedInventoryRequest"]>(
          payload as Record<string, unknown>
        ),
        headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
      })
    );
  },

  getIpKitCertificate(
    certificateId: string
  ): Promise<IpKitReconciliationCertificate> {
    return unwrapResponse(
      client.GET("/api/v1/allocate/rtsm/kits/certificates/{certificateId}", {
        params: { path: { certificateId } },
      })
    ) as unknown as Promise<IpKitReconciliationCertificate>;
  },

  validateIpKitScan(
    studyId: string,
    siteId: string,
    scannedBarcode: string
  ): Promise<IpKitScanValidationResult> {
    const [kitPart, lotPart] = scannedBarcode.split("|");
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/kits/validate-scan", {
        body: {
          study_code: studyId,
          site_code: siteId,
          kit_number: (kitPart ?? scannedBarcode).trim(),
          scanned_lot_number: lotPart ? lotPart.trim() : null,
        },
      })
    ) as unknown as Promise<IpKitScanValidationResult>;
  },

  async listRandomizationSchemes(
    studyId: string
  ): Promise<RandomizationScheme[]> {
    const list = await unwrapResponse(
      client.GET("/api/v1/allocate/randomization/schemes", {
        params: { query: { study_id: studyId } },
      })
    );
    return list.map(normalizeScheme);
  },

  async draftRandomizationScheme(
    payload: RandomizationSchemeDraftRequest,
    changeReason: string
  ): Promise<RandomizationScheme> {
    const scheme = await unwrapResponse(
      client.POST("/api/v1/allocate/randomization/schemes", {
        body: mapAllocateCodes<
          Schemas["Platform_RandomizationSchemeDraftRequest"]
        >(payload as Record<string, unknown>),
        headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
      })
    );
    return normalizeScheme(scheme);
  },

  async approveRandomizationScheme(
    schemeId: string,
    changeReason: string,
    sigToken: string
  ): Promise<RandomizationScheme> {
    const scheme = await unwrapResponse(
      client.POST("/api/v1/allocate/randomization/schemes/{schemeId}/approve", {
        params: { path: { schemeId } },
        headers: {
          "X-Change-Reason": encodeChangeReason(changeReason),
          "X-Sig-Token": sigToken,
        },
      })
    );
    return normalizeScheme(scheme);
  },

  recordSubjectConsent(
    subjectId: string,
    payload: SubjectConsentRequest,
    changeReason?: string
  ): Promise<SubjectConsentResponse> {
    return unwrapResponse(
      client.POST("/api/v1/beacon/subjects/{subjectId}/consent", {
        params: { path: { subjectId } },
        body: payload,
        headers: changeReason
          ? { "X-Change-Reason": encodeChangeReason(changeReason) }
          : undefined,
      })
    ) as unknown as Promise<SubjectConsentResponse>;
  },

  randomizeSubject(
    subjectId: string,
    payload: RandomizeSubjectRequest,
    changeReason: string,
    sigToken: string
  ): Promise<RandomizationResponse> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/subjects/{subjectId}/randomize", {
        params: { path: { subjectId } },
        body: payload,
        headers: {
          "X-Change-Reason": encodeChangeReason(changeReason),
          "X-Sig-Token": sigToken,
        },
      })
    );
  },

  getChainOfCustody(
    studyId: string,
    subjectId: string
  ): Promise<CgtChainOfCustodyTrace> {
    return unwrapResponse(
      client.GET(
        "/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}",
        {
          params: { path: { studyId, subjectId } },
        }
      )
    ) as unknown as Promise<CgtChainOfCustodyTrace>;
  },

  recordCgtApheresis(
    payload: CgtApheresisCreateRequest,
    changeReason: string
  ): Promise<unknown> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/cgt/apheresis", {
        body: mapAllocateCodes<Schemas["Platform_CgtApheresisCreateRequest"]>(
          payload as Record<string, unknown>
        ),
        headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
      })
    );
  },

  recordCgtMilestone(
    payload: CgtMilestoneCreateRequest,
    changeReason: string
  ): Promise<unknown> {
    return unwrapResponse(
      client.POST("/api/v1/allocate/rtsm/cgt/milestone", {
        body: mapAllocateCodes<Schemas["Platform_CgtMilestoneCreateRequest"]>(
          payload as Record<string, unknown>
        ),
        headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
      })
    );
  },

  listCgtCertificates(
    studyId: string
  ): Promise<Array<Record<string, unknown>>> {
    return unwrapResponse(
      client.GET("/api/v1/allocate/rtsm/cgt/certificates/{studyId}", {
        params: { path: { studyId } },
      })
    ) as unknown as Promise<Array<Record<string, unknown>>>;
  },

  listCgtReconciliations(
    studyId: string
  ): Promise<Array<Record<string, unknown>>> {
    return unwrapResponse(
      client.GET("/api/v1/allocate/rtsm/cgt/reconciliations/{studyId}", {
        params: { path: { studyId } },
      })
    ) as unknown as Promise<Array<Record<string, unknown>>>;
  },
};
