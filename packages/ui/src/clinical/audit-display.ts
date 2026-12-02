export interface ClinicalAuditEntry {
  readonly key: string;
  readonly recordLabel: string;
  readonly actionLabel: string;
  readonly actorName: string;
  readonly validAt: string;
  readonly recordedAt: string;
  readonly revision: string;
  readonly reason?: string;
  readonly integrity: "verified" | "failed" | "pending";
}

/** Audit view models carry display values only. Remove raw UUIDs from historical labels. */
export function auditDisplay(text: string): string {
  return text.replace(
    /\b(?:[\da-f]{32}|[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12})\b/gi,
    "[identifier hidden]"
  );
}
