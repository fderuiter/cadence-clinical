import { createOpenApiClient, unwrapResponse } from "../client";
import type { paths } from "../generated/beacon";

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

const client = createOpenApiClient<paths>();

/**
 * Issues a single-use Part 11 signed coordinator liveness fallback for a participant.
 * Kept in its own module so cold-boot / overview chunks that import `executionApi.ts`
 * do not bundle route-only Beacon coordinator fallback endpoints.
 */
export function issueCoordinatorLivenessFallback(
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
}
