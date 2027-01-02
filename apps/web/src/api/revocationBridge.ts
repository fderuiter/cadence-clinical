import { isStepUpAuthFailure } from "ui/session";

const SUBSCRIPTION_EXPIRED_CODE = "K.Subscription.Expired";

const EXPLICIT_REVOCATION_CODES = new Set([
  "k.authority.revoked",
  "k.scope.revoked",
  "k.session.revoked",
  "cadence.authority.revoked",
  "cadence.scope.revoked",
]);

export type ScopeRevocationHandler = (event: {
  readonly department?: string;
  readonly siteId?: string;
  readonly reason: string;
}) => boolean;

let registeredRevocationHandler: ScopeRevocationHandler | null = null;

export function registerScopeRevocationHandler(
  handler: ScopeRevocationHandler | null
): void {
  registeredRevocationHandler = handler;
}

function readNonEmptyString(
  obj: Record<string, unknown> | null,
  key: string
): string | undefined {
  const val = obj?.[key];
  return typeof val === "string" && val.trim() ? val.trim() : undefined;
}

/**
 * Returns true only when an HTTP 403 payload carries an explicit server-issued
 * scope/authority revocation signal rather than an ordinary permission refusal
 * (e.g., `FOLIO.SCOPE_DENIED`, role restriction, or cross-site record denial).
 */
export function isExplicitScopeRevocationSignal(
  body: Record<string, unknown> | null
): boolean {
  if (!body) return false;
  if (body.revoked === true || body.scopeRevoked === true) {
    return true;
  }
  const candidates = [
    readNonEmptyString(body, "code"),
    readNonEmptyString(body, "errorCode"),
    readNonEmptyString(body, "error_code"),
  ];
  for (const candidate of candidates) {
    if (candidate && EXPLICIT_REVOCATION_CODES.has(candidate.toLowerCase())) {
      return true;
    }
  }
  return false;
}

/**
 * Propagates explicit HTTP 403 authority/scope revocation signals to the
 * registered workspace destination registry handler without creating an
 * `api -> router` cycle. Ordinary permission refusals, `K.Subscription.Expired`,
 * and 21 CFR Part 11 step-up failures are ignored.
 */
export function notifyScopeRevokedIfNeeded(
  status: number | null | undefined,
  errorBody: unknown,
  url: string | URL | null = null
): boolean {
  if (status !== 403 || !registeredRevocationHandler) return false;
  const body =
    errorBody && typeof errorBody === "object"
      ? (errorBody as Record<string, unknown>)
      : null;
  if (body?.code === SUBSCRIPTION_EXPIRED_CODE) return false;
  if (isStepUpAuthFailure(url, 403, errorBody)) return false;
  if (!isExplicitScopeRevocationSignal(body)) return false;

  const department = readNonEmptyString(body, "department");
  const siteId = readNonEmptyString(body, "siteId");
  const reason =
    readNonEmptyString(body, "detail") ??
    readNonEmptyString(body, "code") ??
    "authority-scope-revoked";

  return registeredRevocationHandler({ department, siteId, reason });
}
