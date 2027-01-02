import { createOpenApiClient, unwrapResponse } from "./client";
import type { paths } from "./generated/beacon";

export type {
  CgtApheresisCreateRequest,
  CgtChainOfCustodyTrace,
  CgtMilestoneCreateRequest,
  ComplianceStatus,
  IpKitBatchReconciliationRequest,
  IpKitItemReconcileRequest,
  IpKitReconciliationCertificate,
  IpKitScanValidateRequest,
  IpKitScanValidationResult,
  IpKitSeedItem,
  OperationEnvelope,
  ProtocolVersionPayload,
  RandomizationResponse,
  RandomizationScheme,
  RandomizationSchemeDraftRequest,
  RandomizeSubjectRequest,
  SeedInventoryRequest,
  SiteIpKitInventoryItem,
  SubjectConsentRequest,
  SubjectConsentResponse,
} from "./execution/rtsm";

/**
 * Typed client for the .NET Platform Host clinical modules, generated from docs/openapi/platform_openapi.json.
 *
 * Every Platform call in the web app goes through this client (docs/web/API_MIGRATION.md). eCRF forms are not here:
 * they are kernel form instances served by the kernel host (ecrfFormsApi.ts, ADR-2622), and so are their queries
 * (ecrfQueriesApi.ts, #5461). Route-only RTSM, IP kit accountability, CGT, consent, and site-activation endpoints
 * live in `./execution/rtsm.ts` and load on demand so cold-boot shell chunks stay lean.
 */
export interface CoordinatorLivenessFallbackResponse {
  issued: boolean;
  fallback_id: string;
  liveness_jti: string;
  expires_at_utc: string;
  status: string;
}

export interface CoordinatorLivenessFallbackParams {
  studyKey: string;
  participantKey: string;
  siteKey: string;
  reasonText: string;
  sigToken: string;
}

export interface SubjectSummary {
  id: string;
  subject_id: string;
  study_id: string;
  site_id: null | string;
  status: string;
  active_protocol_version: string;
  enrollment_index: number | string;
  enrollment_ref?: null | string;
}

export interface SubjectList {
  items: SubjectSummary[];
  total: number | string;
  limit: number | string;
  offset: number | string;
}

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

export interface SubjectDetail {
  id: string;
  subject_id: string;
  study_id: string;
  status: string;
  site_id: null | string;
  active_protocol_version: string;
  enrollment_index: number | string;
  treatment_group: null | string;
  randomization_seed: null | string;
  investigational_product_id: null | string;
  enrollment_ref?: null | string;
}

export interface SubjectCounts {
  total: number | string;
  counts: {
    [key: string]: number | string;
  };
}

export interface AddSubject {
  studyId: string;
  subjectCode: string;
  siteId?: string;
  reason: string;
}

export interface ListSubjectsQuery {
  studyId: string;
  siteId?: string;
  status?: string;
  q?: string;
  limit?: number;
  offset?: number;
}

export interface GetSubjectCountsQuery {
  studyId: string;
  siteId?: string;
}

const client = createOpenApiClient<paths>();

type RtsmApi = typeof import("./execution/rtsm").executionRtsmApi;

let rtsmPromise: Promise<RtsmApi> | undefined;

const loadRtsm = () =>
  (rtsmPromise ??= import("./execution/rtsm").then(
    (module) => module.executionRtsmApi
  ));

const RTSM_METHODS = [
  "addSubject",
  "changeSubjectState",
  "assignSubjectSite",
  "getSiteComplianceStatus",
  "activateSite",
  "reconcileIpKitBatch",
  "getSiteIpKitInventory",
  "seedSiteIpKitInventory",
  "getIpKitCertificate",
  "validateIpKitScan",
  "listRandomizationSchemes",
  "draftRandomizationScheme",
  "approveRandomizationScheme",
  "recordSubjectConsent",
  "randomizeSubject",
  "getChainOfCustody",
  "recordCgtApheresis",
  "recordCgtMilestone",
  "listCgtCertificates",
  "listCgtReconciliations",
] as const satisfies ReadonlyArray<keyof RtsmApi>;

type CompleteRtsmApi =
  Exclude<keyof RtsmApi, (typeof RTSM_METHODS)[number]> extends never
    ? RtsmApi
    : never;

const rtsmDelegates = Object.fromEntries(
  RTSM_METHODS.map((name) => [
    name,
    (...args: unknown[]) =>
      loadRtsm().then((api) =>
        (api[name] as (...params: unknown[]) => unknown)(...args)
      ),
  ])
) as CompleteRtsmApi;

export interface ExecutionReadOptions {
  signal?: AbortSignal;
}

export const executionApi = {
  /** One page of a study's subjects in enrollment order (GET /api/v1/beacon/subjects). */
  listSubjects(
    query: ListSubjectsQuery,
    options?: ExecutionReadOptions
  ): Promise<SubjectList> {
    return unwrapResponse(
      client.GET("/api/v1/beacon/subjects", {
        params: {
          query: {
            study_id: query.studyId,
            site_id: query.siteId,
            status: query.status,
            q: query.q,
            limit: query.limit,
            offset: query.offset,
          },
        },
        ...(options?.signal ? { signal: options.signal } : {}),
      })
    ) as unknown as Promise<SubjectList>;
  },

  /** Counts a study's subjects grouped by lifecycle status (GET /api/v1/beacon/subjects/counts). */
  getSubjectCounts(
    query: GetSubjectCountsQuery,
    options?: ExecutionReadOptions
  ): Promise<SubjectCounts> {
    return unwrapResponse(
      client.GET("/api/v1/beacon/subjects/counts", {
        params: {
          query: {
            study_id: query.studyId,
            site_id: query.siteId,
          },
        },
        ...(options?.signal ? { signal: options.signal } : {}),
      })
    ) as unknown as Promise<SubjectCounts>;
  },

  /** Full detail for a participant by surrogate UUID or subject code (GET /api/v1/beacon/subjects/{subjectId}). */
  getSubjectDetail(
    subjectId: string,
    options?: ExecutionReadOptions
  ): Promise<SubjectDetail> {
    return unwrapResponse(
      client.GET("/api/v1/beacon/subjects/{subjectId}", {
        params: {
          path: { subjectId },
        },
        ...(options?.signal ? { signal: options.signal } : {}),
      })
    ) as unknown as Promise<SubjectDetail>;
  },

  /** Issues a single-use Part 11 signed coordinator liveness fallback for a participant. */
  issueCoordinatorLivenessFallback(
    params: CoordinatorLivenessFallbackParams
  ): Promise<CoordinatorLivenessFallbackResponse> {
    return unwrapResponse(
      client.POST(
        "/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/consent/liveness-fallback",
        {
          params: {
            path: {
              studyKey: params.studyKey,
              participantKey: params.participantKey,
            },
          },
          body: {
            site_key: params.siteKey,
            reason: params.reasonText,
          },
          headers: {
            "X-Sig-Token": params.sigToken,
            "X-Change-Reason": encodeURIComponent(params.reasonText),
          },
        }
      )
    ) as unknown as Promise<CoordinatorLivenessFallbackResponse>;
  },

  ...rtsmDelegates,
};
