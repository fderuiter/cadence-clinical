/**
 * Cryptographic Contract v3: governed `semantic_action` grammar enforced by
 * `SignatureTokenEndpoints.cs` (`^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*){1,4}$`).
 */
export const SEMANTIC_ACTION_PATTERN =
  /^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*){1,4}$/;

/**
 * Maximum `/api/v1/...` target path length accepted by the gateway step-up endpoint.
 */
export const STEP_UP_ACTION_MAX_LENGTH = 512;

/**
 * Canonical `semantic_action` identifiers shared across Cadence Clinical workflows.
 */
export const SEMANTIC_ACTIONS = /* @__PURE__ */ Object.freeze({
  CTMS_DOA_SIGN_OFF: "ctms.doa.sign_off",
  ECONSENT_CAPTURE: "econsent.consent.capture",
  ECONSENT_RECONSENT_SIGN: "econsent.reconsent.sign",
  CEC_CHAIR_ADJUDICATE: "execution.cec.chair_adjudicate",
  CGT_BEDSIDE_VERIFY: "execution.cgt.bedside_verify",
  CGT_DESTRUCTION_CERTIFICATE: "execution.cgt.destruction_certificate",
  ETMF_DOCUMENT_SIGN_OFF: "etmf.document.sign_off",
  COLLECTION_SIGN: "collection.sign",
  SOA_APPROVE: "designer.soa.approve",
});

/**
 * Validates that a step-up `action` path conforms to `SignatureTokenEndpoints.IsValidActionPath`:
 * starts with `/api/v1/`, length `<= 512`, no whitespace, and no `..` traversal segment.
 *
 * @param {string|null|undefined} action
 * @returns {boolean}
 */
export function isValidStepUpAction(action) {
  if (typeof action !== "string") {
    return false;
  }
  if (action.length === 0 || action.length > STEP_UP_ACTION_MAX_LENGTH) {
    return false;
  }
  if (!action.startsWith("/api/v1/")) {
    return false;
  }
  if (/\s/.test(action) || action.includes("..")) {
    return false;
  }
  return true;
}

/**
 * Validates that a step-up `semantic_action` conforms to the v3 dot-separated snake_case contract.
 *
 * @param {string|null|undefined} semanticAction
 * @returns {boolean}
 */
export function isValidSemanticAction(semanticAction) {
  if (typeof semanticAction !== "string") {
    return false;
  }
  return SEMANTIC_ACTION_PATTERN.test(semanticAction);
}

function createStepUpPayloadError(message) {
  const err = new Error(message);
  err.code = "INVALID_STEP_UP_PAYLOAD";
  return err;
}

/**
 * Builds and validates a Version 3 `/api/v1/auth/signature-verification` request body
 * per `docs/SDLC/Signature_Token_Cryptographic_Contract.md` and `SignatureTokenEndpoints.cs`.
 *
 * @param {{
 *   username?: string | null,
 *   password: string,
 *   totp?: string | null,
 *   action: string,
 *   semanticAction?: string,
 *   semantic_action?: string,
 *   batchId?: string | null,
 *   batch_id?: string | null,
 * }} input
 * @returns {{
 *   username?: string,
 *   password: string,
 *   totp?: string,
 *   action: string,
 *   semantic_action: string,
 *   batch_id?: string,
 * }}
 */
export function buildStepUpVerificationPayload(input = {}) {
  const candidate = input?.password;
  if (typeof candidate !== "string" || candidate.length === 0) {
    throw createStepUpPayloadError(
      "Step-up verification requires a non-empty password."
    );
  }

  const action = typeof input?.action === "string" ? input.action : "";
  if (!isValidStepUpAction(action)) {
    throw createStepUpPayloadError(
      "Step-up verification requires an action path starting with '/api/v1/' (max 512 chars, no whitespace or '..')."
    );
  }

  const rawSemantic = input?.semanticAction ?? input?.semantic_action ?? "";
  const semanticAction =
    typeof rawSemantic === "string" ? rawSemantic.trim() : "";
  if (!isValidSemanticAction(semanticAction)) {
    throw createStepUpPayloadError(
      "Step-up verification requires a valid semantic_action (e.g. 'ctms.doa.sign_off')."
    );
  }

  const payload = {
    password: candidate,
    action,
    semantic_action: semanticAction,
  };

  if (typeof input?.username === "string" && input.username.trim().length > 0) {
    payload.username = input.username.trim();
  }
  if (typeof input?.totp === "string" && input.totp.trim().length > 0) {
    payload.totp = input.totp.trim();
  }
  const rawBatchId = input?.batchId ?? input?.batch_id;
  if (typeof rawBatchId === "string" && rawBatchId.trim().length > 0) {
    payload.batch_id = rawBatchId.trim();
  }

  return payload;
}

/**
 * Canonical gateway path for 21 CFR Part 11 step-up signature verification.
 */
export const STEP_UP_VERIFICATION_PATH = "/api/v1/auth/signature-verification";

/**
 * Resolves the canonical default `semantic_action` for a step-up `action` path
 * when the caller does not pass an explicit `semanticAction`.
 *
 * @param {string | null | undefined} action
 * @returns {string}
 */
export function resolveDefaultSemanticAction(action = "") {
  const normalized = typeof action === "string" ? action : "";
  if (normalized.includes("reconsent")) {
    return SEMANTIC_ACTIONS.ECONSENT_RECONSENT_SIGN;
  }
  if (normalized.includes("capture-consent")) {
    return SEMANTIC_ACTIONS.ECONSENT_CAPTURE;
  }
  if (normalized.includes("doa/sign-off")) {
    return SEMANTIC_ACTIONS.CTMS_DOA_SIGN_OFF;
  }
  if (normalized.includes("sign-off")) {
    return SEMANTIC_ACTIONS.ETMF_DOCUMENT_SIGN_OFF;
  }
  if (normalized.includes("chair-adjudicate")) {
    return SEMANTIC_ACTIONS.CEC_CHAIR_ADJUDICATE;
  }
  if (normalized.includes("bedside-verify")) {
    return SEMANTIC_ACTIONS.CGT_BEDSIDE_VERIFY;
  }
  if (normalized.includes("destruction-certificate")) {
    return SEMANTIC_ACTIONS.CGT_DESTRUCTION_CERTIFICATE;
  }
  if (normalized.includes("/forms/")) {
    return SEMANTIC_ACTIONS.COLLECTION_SIGN;
  }
  if (normalized.includes("/soa/")) {
    return SEMANTIC_ACTIONS.SOA_APPROVE;
  }
  return "execution.signature.verify";
}

/**
 * Builds a validated v3 step-up verification payload, dispatches it to
 * `/api/v1/auth/signature-verification` via the caller-provided `post` transport,
 * and validates the returned `sig_token` unless `requireSigToken` is `false`.
 *
 * @param {{
 *   username?: string | null,
 *   password?: string,
 *   totp?: string | null,
 *   action: string,
 *   semanticAction?: string,
 *   semantic_action?: string,
 *   batchId?: string | null,
 *   batch_id?: string | null,
 * }} input
 * @param {{
 *   post: (path: string, body: Record<string, unknown>) => Promise<any>,
 *   requireSigToken?: boolean,
 *   missingTokenMessage?: string,
 * }} options
 * @returns {Promise<any>}
 */
export async function requestStepUpSignature(input = {}, options = {}) {
  const {
    post,
    requireSigToken = true,
    missingTokenMessage = "Signature verification did not return a signature token.",
  } = options || {};

  if (typeof post !== "function") {
    throw new TypeError(
      "requestStepUpSignature requires an options.post(path, body) transport function."
    );
  }

  const rawSemantic = input?.semanticAction ?? input?.semantic_action;
  const semanticAction =
    typeof rawSemantic === "string" && rawSemantic.trim().length > 0
      ? rawSemantic.trim()
      : resolveDefaultSemanticAction(input?.action);

  const body = buildStepUpVerificationPayload({
    ...input,
    password: input?.password ?? "",
    semanticAction,
  });

  const response = await post(STEP_UP_VERIFICATION_PATH, body);

  if (requireSigToken !== false) {
    const sigToken = response?.sig_token;
    if (typeof sigToken !== "string" || sigToken.length === 0) {
      throw new Error(missingTokenMessage);
    }
  }

  return response;
}
