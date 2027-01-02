import type {
  KernelAuditCheckpoint,
  KernelAuditEvidenceEntry,
} from "../../composables/useKernelProvenanceQueries";

export function parseCheckpointJson(
  rawText: string
): KernelAuditCheckpoint | null {
  try {
    const parsed = JSON.parse(rawText);
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return null;
    }
    return parsed as KernelAuditCheckpoint;
  } catch {
    return null;
  }
}

export function parseAuditEntriesJson(
  rawText: string
): KernelAuditEvidenceEntry[] | null {
  try {
    const parsed = JSON.parse(rawText);
    return Array.isArray(parsed)
      ? (parsed as KernelAuditEvidenceEntry[])
      : null;
  } catch {
    return null;
  }
}

export function parseUploadedAuditBundle(text: string): {
  checkpointText?: string;
  entriesText?: string;
  error?: string;
} {
  try {
    const parsed = JSON.parse(text) as unknown;
    if (Array.isArray(parsed)) {
      return { entriesText: text };
    }
    if (
      parsed &&
      typeof parsed === "object" &&
      Array.isArray((parsed as { entries?: unknown }).entries)
    ) {
      const bundle = parsed as { checkpoint?: unknown; entries: unknown[] };
      return {
        checkpointText:
          bundle.checkpoint && typeof bundle.checkpoint === "object"
            ? JSON.stringify(bundle.checkpoint, null, 2)
            : undefined,
        entriesText: JSON.stringify(bundle.entries, null, 2),
      };
    }
    return {
      error:
        "Uploaded JSON must be an array of audit entries or a bundle containing an entries array.",
    };
  } catch {
    return { error: "Unable to parse the uploaded JSON file." };
  }
}
