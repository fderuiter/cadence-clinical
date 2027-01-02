import { isStepUpAuthFailure } from "ui/session";

const SUBSCRIPTION_EXPIRED_CODE = "K.Subscription.Expired";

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
 * Propagates HTTP 403 authority/scope revocations to the registered workspace
 * destination registry handler without creating an `api -> router` cycle.
 * Excludes `K.Subscription.Expired` and 21 CFR Part 11 step-up failures.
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

  const department = readNonEmptyString(body, "department");
  const siteId = readNonEmptyString(body, "siteId");
  const reason =
    readNonEmptyString(body, "detail") ??
    readNonEmptyString(body, "code") ??
    "http-403-revocation";

  return registeredRevocationHandler({ department, siteId, reason });
}
