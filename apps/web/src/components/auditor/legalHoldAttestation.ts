import {
  buildWorkspaceAttestation,
  formatShortRevisionLabel,
} from "../../features/signatures/attestation";
import type { LegalHoldScope } from "../../composables/useKernelProvenanceQueries";

export function buildPlaceLegalHoldAttestation(
  authStore: Record<string, unknown>,
  scope: LegalHoldScope,
  scopeKey: string
) {
  const targetLabel = `${scope} · ${scopeKey.trim() || "Scope"}`;
  return buildWorkspaceAttestation({
    authStore,
    fallbackRole: "Auditor",
    recordTitle: `Legal Hold Placement · ${targetLabel}`,
    recordType: "21 CFR Part 11 Legal Hold Attestation",
    recordVersion: formatShortRevisionLabel(scope, scopeKey, "New Hold"),
    recordScope: targetLabel,
    siteTimezone: Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC",
    reasons: [
      { code: "APPROVE", label: "Approve & Place Regulatory Legal Hold" },
      { code: "REVIEW", label: "Confirm Legal Preservation Scope" },
    ],
  });
}

export function buildReleaseLegalHoldAttestation(
  authStore: Record<string, unknown>,
  scope: string,
  scopeKey: string,
  holdId: string
) {
  const targetLabel = `${scope} · ${scopeKey}`;
  return buildWorkspaceAttestation({
    authStore,
    fallbackRole: "Auditor",
    recordTitle: `Legal Hold Release · ${targetLabel}`,
    recordType: "21 CFR Part 11 Immutable Release Event",
    recordVersion: formatShortRevisionLabel(scope, holdId, "Active Hold"),
    recordScope: targetLabel,
    siteTimezone: Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC",
    reasons: [
      { code: "APPROVE", label: "Approve & Immutably Release Legal Hold" },
      { code: "REVIEW", label: "Confirm Regulatory Inquiry Closure" },
    ],
  });
}
