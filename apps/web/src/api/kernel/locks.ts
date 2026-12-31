import {
  ASSERTION_ALREADY_LOCKED,
  ASSERTION_LOCKED,
  ASSERTION_SCOPE_NOT_READY,
  ASSERTION_SELF_RELEASE_DENIED,
  assertionErrorCode,
  describeKernelError,
  extractKernelExplanation,
  KERNEL_AUTHORIZATION_DENIED,
  KERNEL_SUBSCRIPTION_EXPIRED,
  lazyKernelAction,
  unversioned,
  type KernelSchemas,
} from "./shared";

const loadRouteTransport = () => import("./locks.transport");
export type KernelLock = KernelSchemas["Kernel_KernelLockResponse"];
export type KernelDatabaseLockCertificate =
  KernelSchemas["Kernel_KernelDatabaseLockCertificateResponse"];
export type KernelStudyLocks = KernelSchemas["Kernel_KernelStudyLocksResponse"];
type RawKernelLockReadiness =
  KernelSchemas["Kernel_KernelLockReadinessResponse"];
export type KernelLockReadiness = Omit<
  RawKernelLockReadiness,
  | "milestone"
  | "screening_enrollment_count"
  | "pending_scheduled_visit_count"
  | "unreviewed_value_count"
> & {
  milestone?: RawKernelLockReadiness["milestone"];
  screening_enrollment_count?: number | string;
  pending_scheduled_visit_count?: number | string;
  unreviewed_value_count?: number | string;
};
export type KernelLockBlocker =
  KernelSchemas["Kernel_KernelLockBlockerResponse"] & {
    site_code?: string | null;
  };
export type KernelLockBlockerKind =
  | "OpenQuery"
  | "MissingRequiredItem"
  | "UnverifiedValue"
  | "UnreviewedValue"
  | "UnsignedForm"
  | "UnopenedVisit"
  | "ScreeningEnrollment"
  | "ErrorFinding";
export type KernelLockKind = KernelSchemas["Kernel_LockKind"];
export type KernelLockMilestone = "InterimCut" | "FinalDatabaseLock";
export type KernelLockMeaning = "Approved" | "Responsibility";
export type StudyExportFormat =
  | "csv"
  | "odm_xml"
  | "dataset_json"
  | "sas_bundle"
  | "r_bundle"
  | "study_archive";
export type StudyExportLockFilter =
  "all" | "locked_only" | "frozen_or_locked" | "unlocked_only";
export type CasebookExportFormat = "json" | "odm_xml" | "html" | "pdf";

export const LOCK_APPLY_ACTION = "/api/v1/kernel/locks";
export const LOCK_APPLY_SEMANTIC_ACTION = "kernel.lock.apply";
export const LOCK_RELEASE_SEMANTIC_ACTION = "kernel.lock.release";

/** Gateway step-up target URL for `POST /api/v1/kernel/locks/{lockRef}/release`. */
export function lockReleaseAction(lockRef: string): string {
  const clean = unversioned(lockRef);
  return `/api/v1/kernel/locks/${clean}/release`;
}

export interface KernelApplyLock {
  studyRef: string;
  scopeRef: string;
  kind: KernelLockKind;
  milestone?: KernelLockMilestone;
  meaning?: KernelLockMeaning;
  lockId?: string | null;
  attestationId?: string | null;
  sigToken: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelReleaseLock {
  lockRef: string;
  studyRef: string;
  meaning?: KernelLockMeaning;
  assertionId?: string | null;
  attestationId?: string | null;
  sigToken: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelStudyLocksQuery {
  activeOnly?: boolean;
  asOf?: string;
  validAt?: string;
  knownAt?: string;
}

export interface KernelLockReadinessQuery {
  limit?: number;
  offset?: number;
}

export interface KernelStudyExportQuery {
  studyRef: string;
  format?: StudyExportFormat;
  lockFilter?: StudyExportLockFilter;
  asOf?: string;
  validAt?: string;
  knownAt?: string;
}

export interface KernelCasebookExportQuery {
  enrollmentRef: string;
  format?: CasebookExportFormat;
  asOf?: string;
  validAt?: string;
  knownAt?: string;
}

/** Formats a concise context summary for a visible `KernelLockBlocker` item. */
export function formatLockBlockerDetail(blocker: KernelLockBlocker): string {
  if (blocker.masked) return "";
  if (blocker.detail) return blocker.detail;
  const parts: string[] = [];
  if (blocker.subject_code) parts.push(blocker.subject_code);
  if (blocker.collection_title) parts.push(blocker.collection_title);
  const item = blocker.item_label || blocker.item_id;
  if (item) parts.push(item);
  if (blocker.rule_id) parts.push(`[${blocker.rule_id}]`);
  if (blocker.query_text) parts.push(blocker.query_text);
  return parts.join(" · ");
}

/** Actionable user-facing explanation when a lock apply or release call fails. */
export function describeLockError(error: unknown): string {
  const code = assertionErrorCode(error);
  const status = (error as { status?: number | null } | null)?.status ?? null;
  if (code === KERNEL_SUBSCRIPTION_EXPIRED) {
    return describeKernelError(error);
  }
  if (code === ASSERTION_SCOPE_NOT_READY) {
    const data =
      ((error as { data?: Record<string, unknown> } | null)?.data as
        Record<string, unknown> | undefined) ??
      (error && typeof error === "object"
        ? (error as Record<string, unknown>)
        : undefined);
    const detail =
      typeof data?.detail === "string" && data.detail.trim()
        ? data.detail.trim()
        : "";
    const explanation = extractKernelExplanation(error);
    const conditionDetails = Array.isArray(explanation?.conditions)
      ? explanation.conditions
          .filter((item) => item && item.met === false)
          .map((item) => item.description?.trim())
          .filter((item): item is string => Boolean(item))
      : [];
    const nextActions = Array.isArray(explanation?.next_actions)
      ? explanation.next_actions
          .map((item) => item?.description?.trim())
          .filter((item): item is string => Boolean(item))
      : [];
    const parts: string[] = [];
    if (detail) {
      parts.push(detail);
    } else if (explanation?.claim) {
      parts.push(explanation.claim);
    }
    if (conditionDetails.length > 0) {
      parts.push(conditionDetails.slice(0, 3).join(" · "));
    }
    if (nextActions.length > 0) {
      parts.push(`Next actions: ${nextActions.slice(0, 3).join(" · ")}`);
    }
    if (parts.length > 0) {
      return parts.join(" ");
    }
    return "This scope has open queries, missing required items, unverified values, unsigned forms, unopened scheduled visits, or unresolved error validation findings that must be resolved before locking. Freeze remains available.";
  }
  if (code === ASSERTION_SELF_RELEASE_DENIED) {
    const explanation = extractKernelExplanation(error);
    if (explanation?.claim) {
      return explanation.claim;
    }
    return "Dual-signer policy: a lock cannot be released by the same signatory who applied it; an independent Sponsor Admin must release it.";
  }
  if (code === ASSERTION_ALREADY_LOCKED || status === 409) {
    const explanation = extractKernelExplanation(error);
    if (explanation?.claim) {
      return explanation.claim;
    }
    return "That lock state already changed; reload and inspect the current locks.";
  }
  if (code === ASSERTION_LOCKED || status === 423) {
    const explanation = extractKernelExplanation(error);
    if (explanation?.claim) {
      return explanation.claim;
    }
    return "A higher or peer lock blocks this change until that lock is released.";
  }
  if (code === KERNEL_AUTHORIZATION_DENIED || status === 403) {
    return "You are not authorised or your step-up signature token could not be verified.";
  }
  return error instanceof Error ? error.message : String(error);
}

export const kernelLocksApi = {
  /** Lists active and historical Frozen and Locked assertions in a study, masked per caller visibility and blinding (GET /api/v1/kernel/studies/{studyRef}/locks). */
  listStudyLocks: lazyKernelAction(loadRouteTransport, "executeListStudyLocks"),

  /** Evaluates all six lock readiness gates (open queries, missing required items, unverified values, unsigned forms, unopened scheduled visits, and unresolved error validation findings) for a study or child scope (`GET /api/v1/kernel/studies/{studyRef}/locks/readiness`). */
  getStudyLockReadiness: lazyKernelAction(
    loadRouteTransport,
    "executeGetStudyLockReadiness"
  ),

  /** Applies a signed Frozen or Locked assertion to a study, site, enrollment, form, or observation (POST /api/v1/kernel/locks). */
  applyLock: lazyKernelAction(loadRouteTransport, "executeApplyLock"),

  /** Releases an active Frozen or Locked assertion with step-up re-authentication and reason (POST /api/v1/kernel/locks/{lockRef}/release). */
  releaseLock: lazyKernelAction(loadRouteTransport, "executeReleaseLock"),

  /** Streams a study clinical snapshot or statistical/regulatory ZIP bundle at optional bitemporal `as_of` (GET /api/v1/kernel/studies/{studyRef}/exports). */
  streamStudyExport: lazyKernelAction(
    loadRouteTransport,
    "executeStreamStudyExport"
  ),

  /** Downloads the detached ECDSA-P256-SHA256 `.sig.json` signature sidecar for a study export version (GET /api/v1/kernel/studies/{studyRef}/exports/{versionId}/signature). */
  downloadStudyExportSignature: lazyKernelAction(
    loadRouteTransport,
    "executeDownloadStudyExportSignature"
  ),

  /** Streams a participant casebook in JSON, CDISC ODM v1.3.2 XML, printable HTML, or certified PDF with `X-Content-Sha256` integrity digest (GET /api/v1/kernel/enrollments/{enrollmentRef}/casebook). */
  streamEnrollmentCasebook: lazyKernelAction(
    loadRouteTransport,
    "executeStreamEnrollmentCasebook"
  ),
};
