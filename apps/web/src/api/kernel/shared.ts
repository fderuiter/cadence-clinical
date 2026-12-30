import {
  buildMutationHeaders,
  buildSignedMutationHeaders,
  extractProblemErrorCode,
  extractProblemFieldErrors,
} from "ui/transport";
import {
  notifySubscriptionExpiredIfNeeded,
  SUBSCRIPTION_EXPIRED_GUIDANCE,
} from "../authorization.js";
import { createOpenApiClient, requestGatewayStream } from "../client";
import type { KernelPaths, KernelSchemas } from "./contracts";

/**
 * Shared OpenAPI client, error helpers, bitemporal query normalizers, and streaming download utilities
 * used across the domain-sliced Clinical Kernel clients in `src/api/kernel/*.ts`.
 */
export type { KernelPaths, KernelSchemas };

export const kernelClient = createOpenApiClient<KernelPaths>();

type KernelActionKeys<TModule> = {
  [K in keyof TModule]: TModule[K] extends (
    ...args: never[]
  ) => Promise<unknown>
    ? K
    : never;
}[keyof TModule];

/**
 * Creates a lazy dynamic-import forwarder to an `execute*` transport helper in a slice's
 * `./<slice>.transport` module, preserving single-source parameter and return type inference
 * alongside the cold-boot chunk boundary.
 */
export function lazyKernelAction<
  TModule extends object,
  K extends KernelActionKeys<TModule>,
>(loadModule: () => Promise<TModule>, actionName: K): TModule[K] {
  return (async (
    ...args: Parameters<
      Extract<TModule[K], (...fnArgs: never[]) => Promise<unknown>>
    >
  ) => {
    const mod = await loadModule();
    const fn = mod[actionName] as (...fnArgs: typeof args) => Promise<unknown>;
    return fn(...args);
  }) as unknown as TModule[K];
}

export const ASSERTION_LOCKED = "K.Assertion.Locked";
export const ASSERTION_ALREADY_LOCKED = "K.Assertion.AlreadyLocked";
export const ASSERTION_SCOPE_NOT_READY = "K.Assertion.ScopeNotReady";
export const ASSERTION_REVISION_STALE = "K.Assertion.RevisionStale";
export const ASSERTION_QUERY_OPEN = "K.Assertion.QueryOpen";
export const ASSERTION_ALREADY_VERIFIED = "K.Assertion.AlreadyVerified";
export const ASSERTION_ALREADY_REVIEWED = "K.Assertion.AlreadyReviewed";
export const ASSERTION_ALREADY_RETRACTED = "K.Assertion.AlreadyRetracted";
export const ASSERTION_SELF_RELEASE_DENIED = "K.Assertion.SelfReleaseDenied";
export const KERNEL_AUTHORIZATION_DENIED = "K.Authorization.Denied";
export const KERNEL_SUBSCRIPTION_EXPIRED = "K.Subscription.Expired";
export const KERNEL_COMMERCIAL_SCOPING_INVALID = "K.Commercial.ScopingInvalid";
export const KERNEL_COMMERCIAL_SCOPING_CAP_EXCEEDED =
  "K.Commercial.ScopingCapExceeded";
export const KERNEL_COMMERCIAL_QUOTE_INVALID = "K.Commercial.QuoteInvalid";
export const KERNEL_COMMERCIAL_ONBOARDING_CALLER_INVALID =
  "K.Commercial.OnboardingCallerInvalid";
export const KERNEL_COMMERCIAL_PRODUCT_FAMILY_NOT_ENTITLED =
  "K.Commercial.ProductFamilyNotEntitled";
export { SUBSCRIPTION_EXPIRED_GUIDANCE };

/** How far and along which edges a lineage read goes, and as of when (ADR-2471). The host's defaults apply to anything left out. */
export interface KernelLineageWindow {
  depth?: number;
  edgeKinds?: string[];
  validAt?: string;
  knownAt?: string;
}

export interface KernelHiddenContent {
  moreExist: boolean;
  reasons: string[];
}

export type KernelHiddenScopesHeader = KernelHiddenContent;

export interface KernelStreamedArtifact {
  blob: Blob;
  filename: string;
  contentType: string;
  contentSha256: string | null;
  generatedAt?: string | null;
  exportVersionId?: string | null;
  exportKeyId?: string | null;
  exportSignatureAlg?: string | null;
  exportCutSource?: string | null;
  hidden?: KernelHiddenContent;
  hiddenScopes?: KernelHiddenScopesHeader | null;
}

/** Extracts the kernel error code (`K.Assertion.Locked`, …) from a failed call, or null. */
export function assertionErrorCode(error: unknown): string | null {
  return extractProblemErrorCode(error);
}

/** True when a thrown error carries `code === "K.Subscription.Expired"`. */
export function isSubscriptionExpiredError(error: unknown): boolean {
  return assertionErrorCode(error) === KERNEL_SUBSCRIPTION_EXPIRED;
}

/** Extracts a structured `Explanation` from an RFC 9457 ProblemDetails error when present (`K-EXP-1`). */
export function extractKernelExplanation(
  error: unknown
): KernelSchemas["Kernel_KernelExplanationResponse"] | null {
  const container =
    (error as { data?: unknown } | null)?.data ?? (error as unknown);
  if (!container || typeof container !== "object") return null;
  const explanation = (container as Record<string, unknown>).explanation;
  if (!explanation || typeof explanation !== "object") return null;
  const record = explanation as Record<string, unknown>;
  if (typeof record.claim !== "string") return null;
  return explanation as KernelSchemas["Kernel_KernelExplanationResponse"];
}

/** Extracts structured field validation errors (`Record<string, string[]>`) from RFC 9457 ProblemDetails. */
export function extractKernelFieldErrors(
  error: unknown
): Record<string, string[]> {
  return extractProblemFieldErrors(error);
}

/** Extracts an actionable error string from RFC 9457 ProblemDetails (including validation/import `errors[]` or field `errors` maps). */
export function describeKernelError(error: unknown): string {
  if (assertionErrorCode(error) === KERNEL_SUBSCRIPTION_EXPIRED) {
    notifySubscriptionExpiredIfNeeded(
      (error as { status?: number | null } | null)?.status ?? 403,
      (error as { data?: unknown } | null)?.data
    );
    return SUBSCRIPTION_EXPIRED_GUIDANCE;
  }
  if (error && typeof error === "object") {
    const data = (error as { data?: unknown }).data;
    if (data && typeof data === "object") {
      const record = data as Record<string, unknown>;
      const detail =
        typeof record.detail === "string" && record.detail.trim()
          ? record.detail.trim()
          : "";
      const arrayProblems = Array.isArray(record.errors)
        ? record.errors.filter(
            (item): item is string =>
              typeof item === "string" && item.trim().length > 0
          )
        : [];
      const fieldErrors = extractKernelFieldErrors(error);
      const fieldProblems = Object.values(fieldErrors).flat();
      const problems = [...arrayProblems, ...fieldProblems];
      if (detail && problems.length > 0) {
        const extra = problems.filter((p) => p !== detail);
        return extra.length > 0 ? `${detail} (${extra.join("; ")})` : detail;
      }
      if (problems.length > 0) return problems.join("; ");
      if (detail) return detail;
    }
  }
  return error instanceof Error ? error.message : String(error);
}

/** True when the reader may not see the object: show its place and `mask`, never guess at the rest. */
export function isMasked(object: { mask: string | null }): boolean {
  return object.mask !== null;
}

/** The NodeRef without its `@version`, as the observation, lock, and proposal routes take it. */
export function unversioned(nodeRef: string): string {
  const at = nodeRef.indexOf("@");
  return at < 0 ? nodeRef : nodeRef.slice(0, at);
}

export const mutationHeaders = buildMutationHeaders;

export function signedMutationHeaders(
  reason: string,
  idempotencyKey: string,
  sigToken: string
) {
  return buildSignedMutationHeaders(reason, idempotencyKey, sigToken);
}

export function windowQuery({
  depth,
  edgeKinds,
  validAt,
  knownAt,
}: KernelLineageWindow) {
  return {
    depth,
    edge_kind: edgeKinds && edgeKinds.length > 0 ? edgeKinds : undefined,
    valid_at: validAt,
    known_at: knownAt,
  };
}

function parseHiddenScopesHeader(
  raw: string | null
): KernelHiddenScopesHeader | null {
  if (!raw) return null;
  let moreExist = false;
  let reasons: string[] = [];
  for (const part of raw.split(";")) {
    const [key, val] = part.split("=").map((s) => s.trim());
    if (key === "more_exist") moreExist = val === "true";
    else if (key === "reasons" && val)
      reasons = val
        .split(",")
        .map((r) => r.trim())
        .filter(Boolean);
  }
  return { moreExist, reasons };
}

export async function streamKernelDownload(
  pathAndQuery: string,
  fallbackFilename: string
): Promise<KernelStreamedArtifact> {
  const { blob, filename, contentType, headers } = await requestGatewayStream(
    pathAndQuery,
    fallbackFilename,
    { method: "GET" }
  );
  const parsedHiddenScopes = parseHiddenScopesHeader(
    headers.get("x-cadence-hidden-scopes")
  );
  const rawHiddenMoreExist = headers.get("x-hidden-more-exist");
  let hidden: KernelHiddenContent;
  if (rawHiddenMoreExist !== null) {
    const moreExist = rawHiddenMoreExist.toLowerCase() === "true";
    const reasons = (headers.get("x-hidden-reasons") ?? "")
      .split(",")
      .map((item) => item.trim())
      .filter((item) => item.length > 0);
    hidden = {
      moreExist,
      reasons:
        reasons.length > 0 ? reasons : (parsedHiddenScopes?.reasons ?? []),
    };
  } else {
    hidden = parsedHiddenScopes ?? { moreExist: false, reasons: [] };
  }
  const hiddenScopes =
    parsedHiddenScopes ?? (rawHiddenMoreExist !== null ? hidden : null);
  return {
    blob,
    filename,
    contentType,
    contentSha256: headers.get("x-content-sha256"),
    generatedAt: headers.get("x-generated-at"),
    exportVersionId: headers.get("x-export-version-id"),
    exportKeyId: headers.get("x-export-key-id"),
    exportSignatureAlg: headers.get("x-export-signature-alg"),
    exportCutSource: headers.get("x-export-cut-source"),
    hidden,
    hiddenScopes,
  };
}

/** Triggers a browser file download from an in-memory streamed Blob. */
export function triggerBrowserDownload(blob: Blob, filename: string): void {
  if (
    typeof document === "undefined" ||
    typeof URL.createObjectURL !== "function"
  ) {
    return;
  }
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  URL.revokeObjectURL(url);
}

export function formatProblemExplanationSummary(
  problem: Record<string, unknown> | null | undefined
): string {
  const rawExp = problem?.explanation;
  if (!rawExp || typeof rawExp !== "object") return "";
  const exp = rawExp as Record<string, unknown>;
  const claim = typeof exp.claim === "string" ? exp.claim.trim() : "";
  const conditions = Array.isArray(exp.conditions) ? exp.conditions : [];
  const unmet = conditions
    .filter(
      (c): c is Record<string, unknown> => Boolean(c) && typeof c === "object"
    )
    .filter((c) => c.met === false && typeof c.description === "string")
    .map((c) => (c.description as string).trim())
    .filter(Boolean);
  if (claim && unmet.length > 0 && !unmet.includes(claim)) {
    return `${claim} (${unmet.join("; ")})`;
  }
  return claim || unmet.join("; ");
}

export function extractExplanationTargets(
  problem: Record<string, unknown> | null | undefined
): Array<{ description: string; target: string }> {
  const rawExp = problem?.explanation;
  const exp =
    rawExp && typeof rawExp === "object"
      ? (rawExp as Record<string, unknown>)
      : null;
  const actions = Array.isArray(exp?.next_actions)
    ? exp.next_actions
    : Array.isArray(exp?.nextActions)
      ? exp.nextActions
      : [];
  return actions
    .filter(
      (a): a is Record<string, unknown> => Boolean(a) && typeof a === "object"
    )
    .filter((a) => typeof a.target === "string" && a.target.length > 0)
    .map((a) => ({
      description:
        typeof a.description === "string" ? a.description : "Inspect blocker",
      target: a.target as string,
    }));
}
