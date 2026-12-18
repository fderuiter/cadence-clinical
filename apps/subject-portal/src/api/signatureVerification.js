import {
  requestStepUpSignature as requestSharedStepUpSignature,
  resolveDefaultSemanticAction,
} from "ui/signing";
import { dispatchApi } from "./client.js";

export { resolveDefaultSemanticAction };

export const PORTAL_MISSING_SIG_TOKEN_MESSAGE =
  "Signature verification service is unavailable or did not issue a signature token. Nothing was saved.";

export const PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT =
  "/api/v1/participant/auth/signature-verification";

/**
 * Dispatches a 21 CFR Part 11 step-up verification request to the isolated
 * participant edge (`POST /api/v1/participant/auth/signature-verification`)
 * by default for the subject portal and validates that a non-empty `sig_token`
 * was issued. Never falls back to the staff `/api/v1/auth/signature-verification` route.
 */
export function requestStepUpSignature(input, options = {}) {
  const { endpoint, ...restOptions } = options;
  const targetEndpoint =
    typeof endpoint === "string" && endpoint.trim().length > 0
      ? endpoint.trim()
      : PARTICIPANT_SIGNATURE_VERIFICATION_ENDPOINT;
  return requestSharedStepUpSignature(input, {
    missingTokenMessage: PORTAL_MISSING_SIG_TOKEN_MESSAGE,
    ...restOptions,
    post: (_defaultPath, body) =>
      dispatchApi(targetEndpoint.replace(/^\/+/, ""), {
        method: "POST",
        body: JSON.stringify(body),
      }),
  });
}
