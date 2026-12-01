/**
 * Shared HTTP transport, 21 CFR Part 11 audit/signature header builders,
 * RFC 8187 X-Change-Reason encoding, and ProblemDetails parsers (ADR-2495, ADR-2551).
 */

export const CHANGE_REASON_HEADER = "X-Change-Reason";
export const MINIMUM_CHANGE_REASON_LENGTH = 10;
export const IDEMPOTENCY_KEY_HEADER = "Idempotency-Key";
export const SIG_TOKEN_HEADER = "X-Sig-Token";

const PRINTABLE_ASCII_RE = /^[\x20-\x7E]*$/;
const RFC8187_PREFIX_RE = /^utf-8'/i;
const ATTR_CHAR_RE = /^[A-Za-z0-9!#$&+\-.^_`|~]$/;

/**
 * Encode an audit change-reason string for safe transmission in HTTP headers (RFC 8187).
 *
 * Pure printable ASCII [0x20-0x7E] strings are returned verbatim unless they begin with
 * a literal "utf-8''" prefix (which is encoded so receivers can distinguish literal text
 * from an RFC 8187 ext-value). Strings containing non-ASCII characters (em-dash, CJK,
 * accented Latin-1) or control characters (\n, \r, \t) are encoded as `UTF-8''<pct-encoded>`.
 *
 * @param {string | null | undefined} reason
 * @returns {string}
 */
export function encodeChangeReason(reason) {
  if (!reason) {
    return "";
  }
  const str = String(reason);
  if (PRINTABLE_ASCII_RE.test(str) && !RFC8187_PREFIX_RE.test(str)) {
    return str;
  }
  const bytes = new TextEncoder().encode(str);
  let out = "UTF-8''";
  for (const byte of bytes) {
    const ch = String.fromCharCode(byte);
    if (byte >= 0x21 && byte <= 0x7e && ATTR_CHAR_RE.test(ch)) {
      out += ch;
    } else {
      out += `%${byte.toString(16).toUpperCase().padStart(2, "0")}`;
    }
  }
  return out;
}

/**
 * Idempotently ensure an already-attached X-Change-Reason header value is header-safe ASCII.
 *
 * Printable ASCII values (including values already encoded via `encodeChangeReason` as
 * `UTF-8''...`) are returned unchanged so headers are never double-encoded when passing
 * through multiple transport wrappers. Raw non-ASCII or control-character values are
 * encoded once with `encodeChangeReason`.
 *
 * @param {string | null | undefined} headerValue
 * @returns {string}
 */
export function ensureEncodedChangeReasonHeader(headerValue) {
  if (!headerValue) {
    return "";
  }
  const str = String(headerValue);
  if (PRINTABLE_ASCII_RE.test(str)) {
    return str;
  }
  return encodeChangeReason(str);
}

/**
 * Build optional 21 CFR Part 11 audit headers (`X-Change-Reason`, `X-Sig-Token`).
 *
 * @param {{ changeReason?: string | null; sigToken?: string | null }} [options]
 * @returns {Record<string, string>}
 */
export function buildAuditHeaders(options) {
  const headers = {};
  if (options?.changeReason) {
    headers[CHANGE_REASON_HEADER] = encodeChangeReason(options.changeReason);
  }
  if (options?.sigToken) {
    headers[SIG_TOKEN_HEADER] = String(options.sigToken);
  }
  return headers;
}

/**
 * Build required GxP mutation headers (`X-Change-Reason` + `Idempotency-Key`).
 *
 * @param {string} reason
 * @param {string} idempotencyKey
 * @returns {Record<string, string>}
 */
export function buildMutationHeaders(reason, idempotencyKey) {
  return {
    [CHANGE_REASON_HEADER]: encodeChangeReason(reason),
    [IDEMPOTENCY_KEY_HEADER]: String(idempotencyKey),
  };
}

/**
 * Build GxP mutation headers with an optional Part 11 electronic signature token (`X-Sig-Token`).
 *
 * @param {string} reason
 * @param {string} idempotencyKey
 * @param {string | null | undefined} [sigToken]
 * @returns {Record<string, string>}
 */
export function buildSignedMutationHeaders(reason, idempotencyKey, sigToken) {
  const headers = buildMutationHeaders(reason, idempotencyKey);
  if (sigToken) {
    headers[SIG_TOKEN_HEADER] = String(sigToken);
  }
  return headers;
}

function unwrapProblemPayload(error) {
  if (!error || typeof error !== "object") {
    return null;
  }
  const candidate = /** @type {Record<string, unknown>} */ (error);
  for (const key of ["data", "body", "problem"]) {
    if (candidate[key] && typeof candidate[key] === "object") {
      return /** @type {Record<string, unknown>} */ (candidate[key]);
    }
  }
  return candidate;
}

/**
 * Extract a structured machine error code from an `ApiError` or RFC 7807/9457 `ProblemDetails` object.
 *
 * Checks `data.code`, `data.error_code`, `data.extensions.code` (or `body`/`problem`), and top-level `code`.
 *
 * @param {unknown} error
 * @returns {string | null}
 */
export function extractProblemErrorCode(error) {
  if (!error || typeof error !== "object") {
    return null;
  }
  const top = /** @type {Record<string, unknown>} */ (error);
  const body = unwrapProblemPayload(error);
  if (body) {
    if (typeof body.code === "string" && body.code.length > 0) {
      return body.code;
    }
    if (typeof body.error_code === "string" && body.error_code.length > 0) {
      return body.error_code;
    }
    if (body.extensions && typeof body.extensions === "object") {
      const ext = /** @type {Record<string, unknown>} */ (body.extensions);
      if (typeof ext.code === "string" && ext.code.length > 0) {
        return ext.code;
      }
    }
  }
  if (typeof top.code === "string" && top.code.length > 0) {
    return top.code;
  }
  return null;
}

/**
 * Normalize field-level validation errors from an `ApiError` or `ProblemDetails` payload
 * into a `Record<string, string[]>` map.
 *
 * Supports `.NET` `HttpValidationProblemDetails.errors`, `extensions.field_errors`,
 * `field_errors`, and FastAPI `detail` validation error arrays.
 *
 * @param {unknown} error
 * @returns {Record<string, string[]>}
 */
export function extractProblemFieldErrors(error) {
  /** @type {Record<string, string[]>} */
  const out = {};
  const body = unwrapProblemPayload(error);
  if (!body) {
    return out;
  }

  const ext =
    body.extensions && typeof body.extensions === "object"
      ? /** @type {Record<string, unknown>} */ (body.extensions)
      : undefined;

  const mapCandidate = body.errors ?? ext?.field_errors ?? body.field_errors;
  if (
    mapCandidate &&
    typeof mapCandidate === "object" &&
    !Array.isArray(mapCandidate)
  ) {
    for (const [key, val] of Object.entries(mapCandidate)) {
      if (Array.isArray(val)) {
        const clean = val
          .map((item) =>
            typeof item === "string" ? item.trim() : String(item)
          )
          .filter((msg) => msg.length > 0);
        if (clean.length > 0) {
          out[key] = clean;
        }
      } else if (val !== null && val !== undefined) {
        const msg = String(val).trim();
        if (msg.length > 0) {
          out[key] = [msg];
        }
      }
    }
    return out;
  }

  if (Array.isArray(body.detail)) {
    for (const item of body.detail) {
      if (item && typeof item === "object") {
        const rec = /** @type {Record<string, unknown>} */ (item);
        const loc = Array.isArray(rec.loc)
          ? rec.loc.filter((part) => part !== "body").join(".")
          : "";
        if (loc && typeof rec.msg === "string" && rec.msg.trim().length > 0) {
          out[loc] = [...(out[loc] ?? []), rec.msg.trim()];
        }
      }
    }
  }
  return out;
}

/**
 * Extract a human-readable message from an RFC 7807 `ProblemDetails`, FastAPI validation,
 * or gateway error payload.
 *
 * @param {unknown} payload
 * @param {string} [fallback=""]
 * @returns {string}
 */
export function extractProblemDetail(payload, fallback = "") {
  if (typeof payload === "string") {
    const trimmed = payload.trim();
    return trimmed || fallback;
  }
  const body = unwrapProblemPayload(payload);
  if (!body) {
    return fallback;
  }
  if (typeof body.detail === "string" && body.detail.trim()) {
    return body.detail.trim();
  }
  if (Array.isArray(body.detail) && body.detail.length > 0) {
    const formatted = body.detail
      .map((entry) => {
        if (typeof entry === "string") return entry;
        if (entry && typeof entry === "object") {
          const rec = /** @type {Record<string, unknown>} */ (entry);
          const loc = Array.isArray(rec.loc) ? rec.loc.join(".") : "";
          const msg = typeof rec.msg === "string" ? rec.msg : "";
          if (loc && msg) return `${loc}: ${msg}`;
          if (msg) return msg;
        }
        return JSON.stringify(entry);
      })
      .filter(Boolean)
      .join("; ");
    if (formatted) {
      return formatted;
    }
  }
  for (const key of ["message", "error", "title"]) {
    const val = body[key];
    if (typeof val === "string" && val.trim()) {
      return val.trim();
    }
  }
  return fallback;
}

/**
 * Parse a download filename from an HTTP `Content-Disposition` header value,
 * supporting both RFC 5987 `filename*=UTF-8''...` and standard `filename=...`.
 *
 * @param {string | null | undefined} dispositionHeader
 * @param {string} fallbackFilename
 * @returns {string}
 */
export function parseContentDispositionFilename(
  dispositionHeader,
  fallbackFilename
) {
  if (!dispositionHeader) {
    return fallbackFilename;
  }
  const utf8Match = dispositionHeader.match(/filename\*=UTF-8''([^;\s]+)/i);
  if (utf8Match?.[1]) {
    try {
      return decodeURIComponent(utf8Match[1]);
    } catch {
      return utf8Match[1];
    }
  }
  const plainMatch = dispositionHeader.match(/filename="?([^";]+)"?/i);
  return plainMatch?.[1]?.trim() || fallbackFilename;
}
