/**
 * Frontend Diagnostic Logging Redaction Utility (`WORK-NFR-711`).
 * Scrubs Bearer tokens, JWTs, API keys, credentials/connection strings,
 * HTTP auth/cookie headers, URL query-string secrets/PHI, clinical identifiers,
 * emails, SSNs, and PHI key-value markers (both unquoted and JSON/quoted forms)
 * before any browser console diagnostic output.
 */

export const REDACTED_MARKER = "[REDACTED]";
const DEFAULT_MAX_LENGTH = 2000;

const SENSITIVE_QUERY_KEYS =
  "token|access_token|refresh_token|id_token|api_key|apikey|key|secret|client_secret|password|pwd|signature|sig|auth|authorization|email|mrn|medical_record_number|ssn|dob|date_of_birth|birth_date|patient_name|patient_id|subject_name|subject_id|participant_name|participant_id|phone|telephone|address";

const SENSITIVE_HEADER_KEYS =
  "authorization|cookie|set-cookie|x-api-key|x-signature-token|x-gateway-secret";

const CREDENTIAL_KEYS =
  "password|pwd|secret|gateway_?secret|token|api_?key|access_token|refresh_token|client_secret|private_key|connection_?string";

const PHI_KEYS =
  "patient_name|patient_id|subject_name|subject_id|participant_name|participant_id|mrn|medical_record_number|dob|date_of_birth|birth_date|ssn|email|phone|telephone|address|diagnosis|clinical_value|first_name|last_name|full_name";

const URL_CREDENTIALS_REGEX =
  /([a-z][a-z0-9+.-]*:\/\/)(?!\[REDACTED\]@)([^/\s:@]+:[^/\s@]+)@/gi;

const QUERY_STRING_SECRET_REGEX = new RegExp(
  `([?&])(${SENSITIVE_QUERY_KEYS})=(?!\\[REDACTED\\])[^&#\\s"'<>]+`,
  "gi"
);

const HEADER_DOUBLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${SENSITIVE_HEADER_KEYS})["']?\\s*[:=]\\s*)"(?!\\[REDACTED\\]")(?:[^"\\\\]|\\\\.)*"`,
  "gi"
);

const HEADER_SINGLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${SENSITIVE_HEADER_KEYS})["']?\\s*[:=]\\s*)'(?!\\[REDACTED\\]')(?:[^'\\\\]|\\\\.)*'`,
  "gi"
);

const HEADER_UNQUOTED_REGEX = new RegExp(
  `\\b(${SENSITIVE_HEADER_KEYS})\\s*[:=]\\s*(?!\\[REDACTED\\])(?!["'])[^\\r\\n,;{}[\\]]+`,
  "gi"
);

const BEARER_TOKEN_REGEX = /\bBearer\s+(?!\[REDACTED\])[A-Za-z0-9\-._~+/]+=*/gi;

const JWT_REGEX =
  /\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b/g;

const API_KEY_PREFIX_REGEX =
  /\b(?:sk-|pk_|ghp_|gho_|glpat-|AKIA|xox[baprs]-)[A-Za-z0-9_-]{8,}\b/g;

const CREDENTIAL_DOUBLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${CREDENTIAL_KEYS})["']?\\s*[:=]\\s*)"(?!\\[REDACTED\\]")(?:[^"\\\\]|\\\\.)*"`,
  "gi"
);

const CREDENTIAL_SINGLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${CREDENTIAL_KEYS})["']?\\s*[:=]\\s*)'(?!\\[REDACTED\\]')(?:[^'\\\\]|\\\\.)*'`,
  "gi"
);

const CREDENTIAL_UNQUOTED_REGEX = new RegExp(
  `\\b(${CREDENTIAL_KEYS})\\s*[:=]\\s*(?!\\[REDACTED\\])(?!["'])[^;\\s,&"'\\r\\n{}[\\]]+`,
  "gi"
);

const PHI_DOUBLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${PHI_KEYS})["']?\\s*[:=]\\s*)"(?!\\[REDACTED\\]")(?:[^"\\\\]|\\\\.)*"`,
  "gi"
);

const PHI_SINGLE_QUOTED_REGEX = new RegExp(
  `(["']?(?:${PHI_KEYS})["']?\\s*[:=]\\s*)'(?!\\[REDACTED\\]')(?:[^'\\\\]|\\\\.)*'`,
  "gi"
);

const PHI_UNQUOTED_REGEX = new RegExp(
  `\\b(${PHI_KEYS})\\s*[:=]\\s*(?!\\[REDACTED\\])(?!["'])[^;\\r\\n,&"'{}[\\])]+`,
  "gi"
);

const CLINICAL_IDENTIFIER_REGEX = /\b(?:MRN|SUBJ|PAT)[-_:]\d{3,12}\b/gi;

const EMAIL_REGEX = /\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b/g;

const SSN_REGEX = /\b\d{3}-\d{2}-\d{4}\b/g;

const DETECTION_PATTERNS: readonly RegExp[] = [
  URL_CREDENTIALS_REGEX,
  QUERY_STRING_SECRET_REGEX,
  HEADER_DOUBLE_QUOTED_REGEX,
  HEADER_SINGLE_QUOTED_REGEX,
  HEADER_UNQUOTED_REGEX,
  BEARER_TOKEN_REGEX,
  JWT_REGEX,
  API_KEY_PREFIX_REGEX,
  CREDENTIAL_DOUBLE_QUOTED_REGEX,
  CREDENTIAL_SINGLE_QUOTED_REGEX,
  CREDENTIAL_UNQUOTED_REGEX,
  PHI_DOUBLE_QUOTED_REGEX,
  PHI_SINGLE_QUOTED_REGEX,
  PHI_UNQUOTED_REGEX,
  CLINICAL_IDENTIFIER_REGEX,
  EMAIL_REGEX,
  SSN_REGEX,
];

const REDACTION_RULES: ReadonlyArray<readonly [RegExp, string]> = [
  [URL_CREDENTIALS_REGEX, `$1${REDACTED_MARKER}@`],
  [QUERY_STRING_SECRET_REGEX, `$1$2=${REDACTED_MARKER}`],
  [HEADER_DOUBLE_QUOTED_REGEX, `$1"${REDACTED_MARKER}"`],
  [HEADER_SINGLE_QUOTED_REGEX, `$1'${REDACTED_MARKER}'`],
  [HEADER_UNQUOTED_REGEX, `$1=${REDACTED_MARKER}`],
  [BEARER_TOKEN_REGEX, `Bearer ${REDACTED_MARKER}`],
  [JWT_REGEX, REDACTED_MARKER],
  [API_KEY_PREFIX_REGEX, REDACTED_MARKER],
  [CREDENTIAL_DOUBLE_QUOTED_REGEX, `$1"${REDACTED_MARKER}"`],
  [CREDENTIAL_SINGLE_QUOTED_REGEX, `$1'${REDACTED_MARKER}'`],
  [CREDENTIAL_UNQUOTED_REGEX, `$1=${REDACTED_MARKER}`],
  [PHI_DOUBLE_QUOTED_REGEX, `$1"${REDACTED_MARKER}"`],
  [PHI_SINGLE_QUOTED_REGEX, `$1'${REDACTED_MARKER}'`],
  [PHI_UNQUOTED_REGEX, `$1=${REDACTED_MARKER}`],
  [CLINICAL_IDENTIFIER_REGEX, REDACTED_MARKER],
  [EMAIL_REGEX, REDACTED_MARKER],
  [SSN_REGEX, REDACTED_MARKER],
];

/**
 * Redacts sensitive tokens, secrets, credentials, URL parameters, and PHI markers
 * from free-form diagnostic text and enforces a length bound.
 */
export function redactDiagnosticText(
  text: string | null | undefined,
  maxLength: number = DEFAULT_MAX_LENGTH
): string {
  if (!text) {
    return "";
  }

  let result = text;
  for (const [pattern, replacement] of REDACTION_RULES) {
    result = result.replace(pattern, replacement);
  }

  if (maxLength > 0 && result.length > maxLength) {
    return result.slice(0, maxLength);
  }

  return result;
}

/**
 * Returns true if the supplied text matches any restricted secret or PHI pattern.
 */
export function containsSensitiveDiagnosticData(
  text: string | null | undefined
): boolean {
  if (!text) {
    return false;
  }

  return DETECTION_PATTERNS.some((pattern) => {
    pattern.lastIndex = 0;
    return pattern.test(text);
  });
}

interface ErrorLikeShape {
  name?: unknown;
  message?: unknown;
  detail?: unknown;
  status?: unknown;
  response?: {
    status?: unknown;
    statusText?: unknown;
    data?: {
      detail?: unknown;
      message?: unknown;
      error?: unknown;
    };
  };
}

function readStringField(value: unknown): string | null {
  return typeof value === "string" && value.trim().length > 0
    ? value.trim()
    : null;
}

function firstLineOf(value: string): string {
  const line = value.split(/\r?\n/)[0];
  return line ? line.trim() : value.trim();
}

function extractErrorStatus(errObj: ErrorLikeShape): number | null {
  if (typeof errObj.response?.status === "number") {
    return errObj.response.status;
  }
  if (typeof errObj.status === "number") {
    return errObj.status;
  }
  return null;
}

function extractErrorDetail(errObj: ErrorLikeShape): string | null {
  const candidates: unknown[] = [
    errObj.response?.data?.detail,
    errObj.response?.data?.message,
    errObj.response?.data?.error,
    errObj.detail,
    errObj.message,
    errObj.response?.statusText,
  ];
  for (const candidate of candidates) {
    const text = readStringField(candidate);
    if (text) {
      return firstLineOf(text);
    }
  }
  return null;
}

function formatObjectError(errObj: ErrorLikeShape, maxLength: number): string {
  const parts: string[] = [];
  const name = readStringField(errObj.name);
  if (name) {
    parts.push(name);
  }

  const status = extractErrorStatus(errObj);
  if (status !== null) {
    parts.push(`HTTP ${status}`);
  }

  const detail = extractErrorDetail(errObj);
  if (detail) {
    parts.push(detail);
  }

  return parts.length > 0
    ? redactDiagnosticText(parts.join(": "), maxLength)
    : "Unhandled error object";
}

/**
 * Extracts a safe, redacted diagnostic summary string from an unknown error value.
 * Never serializes raw error objects, Axios request configs, headers, or full payloads.
 */
export function formatRedactedDiagnosticError(
  error: unknown,
  maxLength: number = DEFAULT_MAX_LENGTH
): string {
  if (error === null || error === undefined) {
    return "Unknown error";
  }

  if (typeof error === "string") {
    return redactDiagnosticText(error, maxLength) || "Unknown error";
  }

  if (error instanceof Error) {
    const name = readStringField(error.name) ?? "Error";
    const firstLine = firstLineOf(error.message);
    const rawSummary = firstLine ? `${name}: ${firstLine}` : name;
    return redactDiagnosticText(rawSummary, maxLength);
  }

  if (typeof error === "object") {
    return formatObjectError(error as ErrorLikeShape, maxLength);
  }

  return redactDiagnosticText(String(error), maxLength);
}
