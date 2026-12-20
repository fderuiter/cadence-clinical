import { unwrapResponse } from "../client";
import {
  atlasClient,
  buildAtlasGovernanceHeaders,
  createAtlasIdempotencyKey,
} from "./shared";
import type {
  ActivateAtlasSiteInput,
  AtlasDoaMutationInput,
  AtlasOperationEnvelopeResponse,
  AtlasSiteComplianceQueryOptions,
  CertifySiteGreenlightInput,
  ComplianceStatusResponse,
  DoaAssignmentRequest,
  DoaPropagationReceipt,
  DoaRevocationRequest,
  EvaluateSiteGreenlightInput,
  SiteGreenlightRequest,
  SiteGreenlightStatus,
} from "./types";

function buildGreenlightBody(
  input: EvaluateSiteGreenlightInput
): SiteGreenlightRequest {
  return {
    tenant_key: input.tenantKey.trim(),
    study_key: input.studyKey.trim(),
    site_key: input.siteKey.trim(),
    country_code: input.countryCode.trim().toUpperCase(),
    regulatory_approved: input.regulatoryApproved,
    contract_executed: input.contractExecuted,
    essential_documents_filed: input.essentialDocumentsFiled,
    staff_delegated: input.staffDelegated,
    training_complete: input.trainingComplete,
    supply_ready: input.supplyReady,
    reason_for_change: input.reasonForChange.trim(),
    study_code: input.studyCode ?? null,
    site_code: input.siteCode ?? null,
    is_overridden: input.isOverridden ?? false,
    override_justification: input.overrideJustification ?? null,
    expected_readiness_revision:
      input.expectedReadinessRevision?.trim() || null,
  };
}

function buildDoaBody(
  input: AtlasDoaMutationInput
): DoaAssignmentRequest & DoaRevocationRequest {
  return {
    tenant_key: input.tenantKey.trim(),
    study_key: input.studyKey.trim(),
    site_key: input.siteKey.trim(),
    assignee_actor_id: input.assigneeActorId.trim(),
    capability: input.capability.trim(),
    scope_key: input.scopeKey?.trim() || null,
    signer_display_name: input.signerDisplayName.trim(),
    signing_intent: input.signingIntent.trim(),
    reason_for_change: input.reasonForChange.trim(),
    signature_token_id: input.signatureTokenId ?? null,
  };
}

export const atlasStartupAndDelegationApi = {
  evaluateSiteGreenlight(
    input: EvaluateSiteGreenlightInput
  ): Promise<SiteGreenlightStatus> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-greenlight-eval");
    return unwrapResponse<SiteGreenlightStatus>(
      atlasClient.POST("/api/v1/atlas/startup/greenlight", {
        body: buildGreenlightBody(input),
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey
        ),
      })
    );
  },

  certifySiteGreenlight(
    input: CertifySiteGreenlightInput
  ): Promise<SiteGreenlightStatus> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-greenlight-certify");
    const expectedRevision = input.expectedReadinessRevision.trim();
    const headers: Record<string, string> = {
      ...buildAtlasGovernanceHeaders(
        input.reasonForChange,
        idempotencyKey,
        input.sigToken
      ),
      ...(expectedRevision ? { "If-Match": `"${expectedRevision}"` } : {}),
    };
    return unwrapResponse<SiteGreenlightStatus>(
      atlasClient.POST("/api/v1/atlas/startup/greenlight/certify", {
        body: buildGreenlightBody(input),
        headers,
      })
    );
  },

  getSiteGreenlight(
    studyKey: string,
    siteKey: string
  ): Promise<SiteGreenlightStatus> {
    return unwrapResponse<SiteGreenlightStatus>(
      atlasClient.GET(
        "/api/v1/atlas/startup/studies/{studyKey}/sites/{siteKey}/greenlight",
        {
          params: {
            path: { studyKey: studyKey.trim(), siteKey: siteKey.trim() },
          },
        }
      )
    );
  },

  grantDelegation(
    input: AtlasDoaMutationInput
  ): Promise<DoaPropagationReceipt> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-doa-grant");
    return unwrapResponse<DoaPropagationReceipt>(
      atlasClient.POST("/api/v1/atlas/delegation/grant", {
        body: buildDoaBody(input),
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  revokeDelegation(
    input: AtlasDoaMutationInput
  ): Promise<DoaPropagationReceipt> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-doa-revoke");
    return unwrapResponse<DoaPropagationReceipt>(
      atlasClient.POST("/api/v1/atlas/delegation/revoke", {
        body: buildDoaBody(input),
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  listDelegations(
    studyKey: string,
    siteKey: string
  ): Promise<DoaPropagationReceipt[]> {
    return unwrapResponse<DoaPropagationReceipt[]>(
      atlasClient.GET(
        "/api/v1/atlas/delegation/studies/{studyKey}/sites/{siteKey}",
        {
          params: {
            path: { studyKey: studyKey.trim(), siteKey: siteKey.trim() },
          },
        }
      )
    );
  },

  activateSite(
    input: ActivateAtlasSiteInput
  ): Promise<AtlasOperationEnvelopeResponse> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-site-activate");
    return unwrapResponse<AtlasOperationEnvelopeResponse>(
      atlasClient.POST("/api/v1/atlas/sites/{siteId}/activate", {
        params: { path: { siteId: input.siteId.trim() } },
        body: { study_id: input.studyId.trim() },
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  getSiteComplianceStatus(
    siteId: string,
    options: AtlasSiteComplianceQueryOptions = {}
  ): Promise<ComplianceStatusResponse> {
    return unwrapResponse<ComplianceStatusResponse>(
      atlasClient.GET("/api/v1/atlas/sites/{siteId}/compliance-status", {
        params: {
          path: { siteId: siteId.trim() },
          query: {
            ...(options.studyId?.trim()
              ? { study_id: options.studyId.trim() }
              : {}),
            ...(options.studyKey?.trim()
              ? { study_key: options.studyKey.trim() }
              : {}),
            ...(options.milestone?.trim()
              ? { milestone: options.milestone.trim() }
              : {}),
            ...(options.validAt?.trim()
              ? { valid_at: options.validAt.trim() }
              : {}),
            ...(options.knownAt?.trim()
              ? { known_at: options.knownAt.trim() }
              : {}),
          },
        },
      })
    );
  },
};
