/**
 * A small debounce utility that limits function execution during rapid invocation.
 *
 * @param {Function} func - The function to debounce.
 * @param {number} wait - The delay in milliseconds before executing the function.
 * @returns {Function} The debounced function.
 */
export function debounce(func, wait) {
  let timeout = null;
  let pendingArgs = null;
  let pendingContext = null;

  function debounced(...args) {
    pendingContext = this;
    pendingArgs = args;
    if (timeout !== null) {
      clearTimeout(timeout);
    }
    timeout = setTimeout(() => {
      const ctx = pendingContext;
      const callArgs = pendingArgs;
      timeout = null;
      pendingContext = null;
      pendingArgs = null;
      func.apply(ctx, callArgs);
    }, wait);
  }

  debounced.flush = function flushDebounced() {
    if (timeout === null) {
      return undefined;
    }
    clearTimeout(timeout);
    const ctx = pendingContext;
    const callArgs = pendingArgs;
    timeout = null;
    pendingContext = null;
    pendingArgs = null;
    return func.apply(ctx, callArgs);
  };

  debounced.cancel = function cancelDebounced() {
    if (timeout !== null) {
      clearTimeout(timeout);
      timeout = null;
    }
    pendingContext = null;
    pendingArgs = null;
  };

  debounced.pending = function isDebouncedPending() {
    return timeout !== null;
  };

  return debounced;
}

export {
  createConditionRowHTML,
  createRuleEditorHTML,
  serializeConditionsTree,
  deserializeConditionsTree,
  createSrOnlyActionButton,
} from "./src/builders.js";

export {
  canonicalSerialize,
  generateCanonicalSignature,
  generateGatewaySignature,
  verifyGatewaySignature,
  sha256,
  validateField,
  buildLedgerBlock,
  encryptAESGCM,
  decryptAESGCM,
  deriveSessionKey,
  deriveKeyFromPIN,
  SEMANTIC_ACTION_PATTERN,
  STEP_UP_ACTION_MAX_LENGTH,
  SEMANTIC_ACTIONS,
  isValidStepUpAction,
  isValidSemanticAction,
  buildStepUpVerificationPayload,
  formatCgtBedsideBindingId,
  formatCgtDestructionBindingId,
  STEP_UP_VERIFICATION_PATH,
  resolveDefaultSemanticAction,
  requestStepUpSignature,
  SIGNATURE_OTHER_REASON,
  SIGNATURE_PASSWORD_INPUT_ATTRS,
  CANONICAL_SIGNER_ROLES,
  DEFAULT_PART11_SIGNING_MEANINGS,
  formatSigningMeaningLabel,
  normalizeSigningMeanings,
  formatAttestationTimestamp,
  requiresCustomSignatureReason,
  resolveSignatureReason,
  deriveSignerRoleFromClaims,
} from "./signing.js";

export {
  DEFAULT_AUTH_RETURN_URL_KEY,
  sanitizeReturnUrl,
  saveAuthReturnUrl,
  peekAuthReturnUrl,
  consumeAuthReturnUrl,
  clearAuthReturnUrl,
  resolveOidcRedirectUri,
  isStepUpAuthFailure,
  createOidcSessionCoordinator,
} from "./session.js";

export {
  isCanonicalGuid,
  parseClaimStringList,
  decodeJwtPayloadClaims,
  extractAssignedStudies,
  extractAssignedSites,
  extractPrimaryStudyId,
  extractPrimarySiteId,
  extractTenantId,
  isForbiddenScopeError,
  formatScopeForbiddenGuidance,
} from "./callerScope.js";

export {
  normalizeApprovedConsent,
  shapeComprehensionAnswers,
  interpretComprehensionResult,
} from "./econsent.js";

export {
  CHANGE_REASON_HEADER,
  MINIMUM_CHANGE_REASON_LENGTH,
  IDEMPOTENCY_KEY_HEADER,
  SIG_TOKEN_HEADER,
  encodeChangeReason,
  ensureEncodedChangeReasonHeader,
  buildAuditHeaders,
  buildMutationHeaders,
  buildSignedMutationHeaders,
  extractProblemErrorCode,
  extractProblemFieldErrors,
  extractProblemDetail,
  parseContentDispositionFilename,
} from "./transport.js";

export * from "./src/index.js";

/**
 * @typedef {"bell" | "globe" | "help-circle" | "info" | "menu" | "search" | "x"} ClinicalShellIconName
 */

/**
 * @typedef {"alert-circle" | "alert-triangle" | "book-open" | "calendar" | "camera" | "check" | "check-circle" | "chevron-down" | "chevron-left" | "chevron-right" | "chevron-up" | "clipboard-list" | "clock" | "copy" | "download" | "edit" | "external-link" | "file-signature" | "file-text" | "flask-conical" | "folder" | "lock" | "mail" | "message-square" | "mic" | "phone" | "plus" | "refresh" | "shield-check" | "sparkles" | "stethoscope" | "ticket" | "trash" | "trending-up" | "unlock" | "upload" | "users" | "video" | "wallet" | "x-circle"} ClinicalRouteIconName
 */

/**
 * @typedef {ClinicalShellIconName | ClinicalRouteIconName} ClinicalIconName
 */

// Dynamic Hover Pointer Capability Detection
export function initHoverDetection() {
  if (typeof window !== "undefined" && typeof document !== "undefined") {
    if (typeof window.matchMedia === "function") {
      const mediaQuery = window.matchMedia("(hover: hover)");
      const updateHoverClass = (e) => {
        if (e.matches) {
          document.body.classList.add("can-hover");
        } else {
          document.body.classList.remove("can-hover");
        }
      };

      updateHoverClass(mediaQuery);
      if (mediaQuery.addEventListener) {
        mediaQuery.addEventListener("change", updateHoverClass);
      } else if (mediaQuery.addListener) {
        mediaQuery.addListener(updateHoverClass);
      }
    } else {
      document.body.classList.add("can-hover");
    }
  }
}

initHoverDetection();
