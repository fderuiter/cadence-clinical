import {
  buildWorkspaceAttestation,
  formatShortRevisionLabel,
} from "../../features/signatures/attestation";

export function buildBinderAttestation(
  authStore: Record<string, unknown>,
  studyCode: string,
  merkleRootDigest?: string
) {
  return buildWorkspaceAttestation({
    authStore,
    fallbackRole: "Auditor",
    recordTitle: `Inspection Binder · ${studyCode}`,
    recordType: "ISO 19005-2 PDF/A-2b Binder",
    recordVersion: formatShortRevisionLabel(
      studyCode,
      merkleRootDigest || undefined,
      "Current Merkle Seal"
    ),
    recordScope: studyCode,
    siteTimezone: Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC",
    reasons: [
      { code: "APPROVE", label: "Approve & Seal Regulatory Inspection Binder" },
      { code: "REVIEW", label: "Verify Inspection Evidence Completeness" },
    ],
  });
}
