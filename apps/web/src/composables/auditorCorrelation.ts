import type {
  AttributedAuditEntry,
  CoreSignatureReceipt,
  KernelAuditEvidenceEntry,
} from "../api/auditor";

interface ParsedChangesPayload {
  summary: string;
  oldValue: unknown;
  newValue: unknown;
  embeddedSignatureId: string | null;
}

function formatInlineValue(val: unknown): string {
  if (val === null || val === undefined) return "—";
  if (typeof val !== "object") return String(val);
  try {
    return JSON.stringify(val);
  } catch {
    return String(val);
  }
}

function extractBeforeAfterDiff(
  parsed: Record<string, unknown>,
  sigId: string | null
): ParsedChangesPayload {
  const before = parsed.before ?? null;
  const after = parsed.after ?? null;
  const field = typeof parsed.field === "string" ? parsed.field.trim() : "";
  const explicitSummary =
    typeof parsed.summary === "string" ? parsed.summary.trim() : "";
  const prefix = field ? `${field}: ` : "";
  const summary =
    explicitSummary ||
    `${prefix}${formatInlineValue(before)} → ${formatInlineValue(after)}`;
  return {
    summary,
    oldValue: before,
    newValue: after,
    embeddedSignatureId: sigId,
  };
}

function extractDiffSummary(
  parsed: Record<string, unknown>,
  sigId: string | null
): ParsedChangesPayload | null {
  if ("before" in parsed || "after" in parsed) {
    return extractBeforeAfterDiff(parsed, sigId);
  }
  if ("old_value" in parsed || "new_value" in parsed) {
    return {
      summary: `${formatInlineValue(parsed.old_value)} → ${formatInlineValue(parsed.new_value)}`,
      oldValue: parsed.old_value ?? null,
      newValue: parsed.new_value ?? null,
      embeddedSignatureId: sigId,
    };
  }
  return null;
}

function summarizeObjectPayload(
  parsed: Record<string, unknown>,
  raw: string,
  sigId: string | null
): ParsedChangesPayload {
  const preview = Object.keys(parsed)
    .filter((k) => k !== "signature_id")
    .slice(0, 3)
    .map((k) => `${k}: ${formatInlineValue(parsed[k])}`)
    .join(" · ");
  return {
    summary: preview || raw.slice(0, 120),
    oldValue: null,
    newValue: parsed,
    embeddedSignatureId: sigId,
  };
}

function parseChangesPayload(raw: string): ParsedChangesPayload {
  if (!raw?.trim()) {
    return {
      summary: "Recorded change event",
      oldValue: null,
      newValue: null,
      embeddedSignatureId: null,
    };
  }
  try {
    const parsed = JSON.parse(raw) as Record<string, unknown>;
    if (parsed && typeof parsed === "object") {
      const sigId =
        typeof parsed.signature_id === "string" ? parsed.signature_id : null;
      return (
        extractDiffSummary(parsed, sigId) ??
        summarizeObjectPayload(parsed, raw, sigId)
      );
    }
  } catch {
    // Non-JSON payload falls back to plain string
  }
  return {
    summary: raw.slice(0, 140),
    oldValue: null,
    newValue: raw,
    embeddedSignatureId: null,
  };
}

interface ReceiptLookupMaps {
  bySignatureId: Map<string, CoreSignatureReceipt>;
  byEntityRevision: Map<string, CoreSignatureReceipt>;
  byEntityKey: Map<string, CoreSignatureReceipt>;
}

function buildReceiptLookupMaps(
  receipts: ReadonlyArray<CoreSignatureReceipt>
): ReceiptLookupMaps {
  const bySignatureId = new Map<string, CoreSignatureReceipt>();
  const byEntityRevision = new Map<string, CoreSignatureReceipt>();
  const byEntityKey = new Map<string, CoreSignatureReceipt>();

  for (const r of receipts) {
    bySignatureId.set(r.signature_id, r);
    const entity = r.target_entity.toLowerCase();
    const key = r.target_entity_key.toLowerCase();
    const revKey = `${entity}::${key}::${r.target_revision}`;
    if (!byEntityRevision.has(revKey)) byEntityRevision.set(revKey, r);
    const entityKey = `${entity}::${key}`;
    if (!byEntityKey.has(entityKey)) byEntityKey.set(entityKey, r);
  }
  return { bySignatureId, byEntityRevision, byEntityKey };
}

function resolveLinkedReceipt(
  maps: ReceiptLookupMaps,
  sigId: string | null,
  entityType: string,
  entityId: string,
  version: number | null
): CoreSignatureReceipt | null {
  if (sigId) {
    const direct = maps.bySignatureId.get(sigId);
    if (direct) return direct;
  }
  if (!entityType || !entityId) return null;
  if (version !== null) {
    const exact = maps.byEntityRevision.get(
      `${entityType}::${entityId}::${version}`
    );
    if (exact) return exact;
  }
  return maps.byEntityKey.get(`${entityType}::${entityId}`) ?? null;
}

function extractHashChainFields(entry: KernelAuditEvidenceEntry) {
  return {
    reason_for_change: entry.reason_for_change || "",
    predecessor_hash: entry.predecessor_hash || "",
    entry_hash: entry.hash || "",
    hash_version: entry.hash_version || "",
  };
}

function toAttributedEntry(
  entry: KernelAuditEvidenceEntry,
  maps: ReceiptLookupMaps,
  checkpointSeq: number | null
): AttributedAuditEntry {
  const changesRaw = entry.changes || "";
  const parsed = parseChangesPayload(changesRaw);
  const entityType = (entry.aggregate_type || "").toLowerCase();
  const entityId = (entry.aggregate_id || "").toLowerCase();
  const version =
    entry.aggregate_version != null ? Number(entry.aggregate_version) : null;

  return {
    id: entry.id,
    sequence: Number(entry.sequence),
    recorded_at_utc: entry.recorded_at,
    occurred_valid_utc: entry.occurred_valid ?? null,
    actor_id: entry.actor_id,
    delegated_client_id: entry.delegated_client_id ?? null,
    action: entry.action,
    outcome: entry.outcome,
    aggregate_type: entry.aggregate_type ?? null,
    aggregate_id: entry.aggregate_id ?? null,
    aggregate_version: version,
    changes_raw: changesRaw,
    changes_summary: parsed.summary,
    old_value: parsed.oldValue,
    new_value: parsed.newValue,
    ...extractHashChainFields(entry),
    checkpoint_sequence: checkpointSeq,
    signature_receipt: resolveLinkedReceipt(
      maps,
      parsed.embeddedSignatureId,
      entityType,
      entityId,
      version
    ),
  };
}

/**
 * Correlates live Kernel audit entries with Core Part 11 signature receipts in memory
 * by `(target_entity, target_entity_key, target_revision)` or embedded `signature_id`
 * without cross-schema SQL joins.
 */
export function correlateAuditEntriesWithReceipts(
  entries: ReadonlyArray<KernelAuditEvidenceEntry>,
  receipts: ReadonlyArray<CoreSignatureReceipt>,
  checkpointSequence: number | string | null = null
): AttributedAuditEntry[] {
  const maps = buildReceiptLookupMaps(receipts);
  const parsedCheckpoint =
    checkpointSequence != null ? Number(checkpointSequence) : null;
  return entries.map((entry) =>
    toAttributedEntry(entry, maps, parsedCheckpoint)
  );
}
