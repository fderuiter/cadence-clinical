import { unwrapResponse } from "../client";
import {
  assertionErrorCode,
  describeKernelError,
  kernelClient,
  signedMutationHeaders,
  type KernelSchemas,
} from "./shared";

/**
 * Domain-sliced Clinical Kernel client for signed audit checkpoints,
 * legal-hold governance, and retained disposition decisions (`PLAT-FEAT-703` Reqs 5 & 8).
 */
export type KernelAuditCheckpoint =
  KernelSchemas["Kernel_KernelAuditCheckpointResponse"];
export type KernelAuditCheckpointVerification =
  KernelSchemas["Kernel_KernelAuditCheckpointVerificationResponse"];
export type KernelVerifyAuditCheckpointRequest =
  KernelSchemas["Kernel_KernelVerifyAuditCheckpointRequest"];
export type KernelAuditEvidenceEntry =
  KernelSchemas["Kernel_KernelAuditEvidenceEntryResponse"];
export type KernelLegalHold = KernelSchemas["Kernel_KernelLegalHoldResponse"];
export type KernelDispositionDecision =
  KernelSchemas["Kernel_KernelDispositionDecisionResponse"];
export type LegalHoldScope = "Tenant" | "Study" | "Subject" | "RecordClass";

export const LEGAL_HOLD_SCOPES: ReadonlyArray<LegalHoldScope> = [
  "Tenant",
  "Study",
  "Subject",
  "RecordClass",
];

export const MAX_CHECKPOINT_VERIFY_ENTRIES = 10_000;
export const MAX_CHECKPOINT_VERIFY_BYTES = 10 * 1024 * 1024;
export const CAPABILITY_LEGAL_HOLD_PLACE = "governance.legal_hold.place";
export const CAPABILITY_LEGAL_HOLD_RELEASE = "governance.legal_hold.release";
export const VERIFICATION_SCOPE_HOST = "host_configured_key";
export const VERIFICATION_SCOPE_CALLER = "caller_supplied_key_only";

export interface KernelVerifyAuditCheckpointInput {
  checkpoint: KernelAuditCheckpoint;
  entries: KernelAuditEvidenceEntry[];
  publicKeyPem?: string | null;
  expectedCutoffAtUtc?: string | null;
}

export interface KernelPlaceLegalHoldInput {
  scope: LegalHoldScope;
  scopeKey: string;
  reason: string;
  holdId?: string | null;
  idempotencyKey: string;
  sigToken: string;
}

export interface KernelReleaseLegalHoldInput {
  holdId: string;
  reason: string;
  idempotencyKey: string;
  sigToken: string;
}

export interface LegalHoldCapabilityStatus {
  canPlace: boolean;
  canRelease: boolean;
  placeReason: string;
  releaseReason: string;
}

export interface CheckpointVerifyPreflightResult {
  ok: boolean;
  error?: string;
  entryCount: number;
  byteLength: number;
}

const KERNEL_PROVENANCE_ERROR_MESSAGES: Record<string, string> = {
  "K.LegalHold.AlreadyReleased":
    "This legal hold has already been released. Refresh the list to view its release event.",
  "K.LegalHold.HoldAlreadyReleased":
    "This legal hold has already been released. Refresh the list to view its release event.",
  "K.LegalHold.StudyNotFound":
    "The specified study was not found in this tenant. Confirm the study code or reference and try again.",
  "K.LegalHold.ScopeKeyRequired":
    "A valid scope key is required for the selected legal-hold scope.",
  "K.LegalHold.NotFound":
    "The requested legal hold was not found in this tenant.",
  "K.Authorization.Denied":
    "You do not have authority to perform this governance action under your current role.",
  "K.AuditCheckpoint.VerifierAccountabilityRequired":
    "Checkpoint verification requires a named, accountable signed-in user.",
  "K.AuditCheckpoint.VerificationPayloadTooLarge":
    "Verification payload exceeds the maximum synchronous limit (10,000 entries or 10 MiB).",
  "K.AuditCheckpoint.VerificationRequestInvalid":
    "Checkpoint verification request is invalid. Confirm both the checkpoint envelope and entries array are valid JSON.",
};

export function validateCheckpointVerifyPayload(
  payload: KernelVerifyAuditCheckpointRequest
): CheckpointVerifyPreflightResult {
  const entries = Array.isArray(payload.entries) ? payload.entries : [];
  const entryCount = entries.length;
  if (entryCount > MAX_CHECKPOINT_VERIFY_ENTRIES) {
    return {
      ok: false,
      entryCount,
      byteLength: 0,
      error: `Verification payload contains ${entryCount.toLocaleString()} entries, which exceeds the ${MAX_CHECKPOINT_VERIFY_ENTRIES.toLocaleString()}-entry synchronous limit. Export a smaller audit window and retry.`,
    };
  }

  const byteLength = new TextEncoder().encode(
    JSON.stringify(payload)
  ).byteLength;
  if (byteLength > MAX_CHECKPOINT_VERIFY_BYTES) {
    const sizeMiB = (byteLength / (1024 * 1024)).toFixed(2);
    return {
      ok: false,
      entryCount,
      byteLength,
      error: `Verification payload is ${sizeMiB} MiB, which exceeds the 10 MiB request size limit. Reduce the exported audit stream size and retry.`,
    };
  }

  return { ok: true, entryCount, byteLength };
}

export function buildLegalHoldIdempotencyKey(
  action: "place" | "release",
  discriminator: string,
  reason: string
): string {
  const norm = (value: string, maxLen: number) =>
    value
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9._-]+/g, "-")
      .slice(0, maxLen);
  let hash = 2166136261;
  const seed = `${action}:${discriminator.trim()}:${reason.trim()}`;
  for (let i = 0; i < seed.length; i += 1) {
    hash ^= seed.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  const digest = (hash >>> 0).toString(16).padStart(8, "0");
  return `lh-${action}-${norm(discriminator, 48) || "scope"}-${norm(reason, 32) || "reason"}-${digest}`;
}

export function getKernelErrorStatus(error: unknown): number | null {
  if (!error || typeof error !== "object") return null;
  const direct = (error as { status?: unknown }).status;
  if (typeof direct === "number") return direct;
  const nested = (error as { response?: { status?: unknown } }).response
    ?.status;
  return typeof nested === "number" ? nested : null;
}

export function formatKernelProvenanceError(
  error: unknown,
  fallback = "Unable to complete kernel provenance request."
): string {
  const code = assertionErrorCode(error);
  if (code && KERNEL_PROVENANCE_ERROR_MESSAGES[code]) {
    return KERNEL_PROVENANCE_ERROR_MESSAGES[code];
  }
  const described = describeKernelError(error);
  return described && described !== "[object Object]" ? described : fallback;
}

export const kernelAuditProvenanceApi = {
  getLatestAuditCheckpoint(): Promise<KernelAuditCheckpoint> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/evidence/audit/checkpoints/latest")
    );
  },

  async verifyAuditCheckpoint(
    input: KernelVerifyAuditCheckpointInput
  ): Promise<KernelAuditCheckpointVerification> {
    const body: KernelVerifyAuditCheckpointRequest = {
      checkpoint: input.checkpoint,
      entries: input.entries,
      public_key_pem: input.publicKeyPem?.trim() || null,
      expected_cutoff_at_utc: input.expectedCutoffAtUtc?.trim() || null,
    };
    const preflight = validateCheckpointVerifyPayload(body);
    if (!preflight.ok) {
      throw new Error(
        preflight.error || "Checkpoint verification payload exceeds limits."
      );
    }
    return unwrapResponse(
      kernelClient.POST("/api/v1/kernel/evidence/audit/checkpoints/verify", {
        body,
      })
    );
  },

  listLegalHolds(includeReleased = false): Promise<KernelLegalHold[]> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/governance/legal-holds", {
        params: {
          query: includeReleased ? { include_released: true } : {},
        },
      })
    );
  },

  placeLegalHold(input: KernelPlaceLegalHoldInput): Promise<KernelLegalHold> {
    const trimmedReason = input.reason.trim();
    return unwrapResponse(
      kernelClient.POST("/api/v1/kernel/governance/legal-holds", {
        body: {
          scope: input.scope,
          scope_key: input.scopeKey.trim(),
          reason: trimmedReason,
          ...(input.holdId ? { hold_id: input.holdId } : {}),
        },
        headers: signedMutationHeaders(
          trimmedReason,
          input.idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  releaseLegalHold(
    input: KernelReleaseLegalHoldInput
  ): Promise<KernelLegalHold> {
    const trimmedReason = input.reason.trim();
    return unwrapResponse(
      kernelClient.POST(
        "/api/v1/kernel/governance/legal-holds/{holdId}/release",
        {
          params: { path: { holdId: input.holdId } },
          body: { reason: trimmedReason },
          headers: signedMutationHeaders(
            trimmedReason,
            input.idempotencyKey,
            input.sigToken
          ),
        }
      )
    );
  },

  listDispositionDecisions(): Promise<KernelDispositionDecision[]> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/governance/disposition-decisions")
    );
  },

  async checkLegalHoldCapabilities(
    resource = "tenant:current"
  ): Promise<LegalHoldCapabilityStatus> {
    const probe = (capability: string) =>
      unwrapResponse(
        kernelClient.GET("/api/v1/kernel/authorization/can-i", {
          params: { query: { capability, resource } },
        })
      );
    const [placeRes, releaseRes] = await Promise.allSettled([
      probe(CAPABILITY_LEGAL_HOLD_PLACE),
      probe(CAPABILITY_LEGAL_HOLD_RELEASE),
    ]);
    const placeDecision =
      placeRes.status === "fulfilled" ? placeRes.value : null;
    const releaseDecision =
      releaseRes.status === "fulfilled" ? releaseRes.value : null;
    return {
      canPlace: Boolean(placeDecision?.permitted),
      canRelease: Boolean(releaseDecision?.permitted),
      placeReason:
        placeDecision?.reason?.trim() ||
        "Placing a legal hold requires QA custodian governance authority.",
      releaseReason:
        releaseDecision?.reason?.trim() ||
        "Releasing a legal hold requires QA custodian governance authority.",
    };
  },
};
