export const CHANGE_REASON_HEADER: "X-Change-Reason";
export const MINIMUM_CHANGE_REASON_LENGTH: 10;
export const IDEMPOTENCY_KEY_HEADER: "Idempotency-Key";
export const SIG_TOKEN_HEADER: "X-Sig-Token";

export interface AuditHeaderOptions {
  changeReason?: string | null;
  sigToken?: string | null;
}

export function encodeChangeReason(reason: string | null | undefined): string;
export function ensureEncodedChangeReasonHeader(
  headerValue: string | null | undefined
): string;
export function buildAuditHeaders(
  options?: AuditHeaderOptions
): Record<string, string>;
export function buildMutationHeaders(
  reason: string,
  idempotencyKey: string
): Record<string, string>;
export function buildSignedMutationHeaders(
  reason: string,
  idempotencyKey: string,
  sigToken?: string | null
): Record<string, string>;
export function extractProblemErrorCode(error: unknown): string | null;
export function extractProblemFieldErrors(
  error: unknown
): Record<string, string[]>;
export function extractProblemDetail(
  payload: unknown,
  fallback?: string
): string;
export function parseContentDispositionFilename(
  dispositionHeader: string | null | undefined,
  fallbackFilename: string
): string;
