/**
 * Payload normalization helpers for .NET camelCase and Python snake_case eTMF records.
 */

export { inferRegulatedDocumentMimeType } from "../../utils/etmfMime";

export function normalizeClassificationCandidate(
  raw: Record<string, unknown> | null
) {
  if (!raw || typeof raw !== "object") return raw;
  return {
    ...raw,
    zone: raw.zone,
    section: raw.section,
    artifact_code: (raw.artifact_code ?? raw.artifactCode ?? "") as string,
    artifact_type: (raw.artifact_type ?? raw.artifactType ?? "") as string,
    confidence: raw.confidence,
  };
}

export function normalizeIntelligenceReport(raw: unknown) {
  if (!raw || typeof raw !== "object") return raw;
  const r = raw as Record<string, unknown>;
  const primary = (r.primary_classification ?? r.primaryClassification) as
    Record<string, unknown> | undefined;
  const alternatives = (r.alternative_candidates ?? r.alternativeCandidates) as
    Array<Record<string, unknown>> | undefined;
  return {
    ...r,
    document_id: r.document_id ?? r.documentId ?? null,
    mime_type: r.mime_type ?? r.mimeType ?? "application/pdf",
    sha256_hash: r.sha256_hash ?? r.sha256Hash ?? "",
    confidence_tier: r.confidence_tier ?? r.confidenceTier ?? "MEDIUM",
    qc_recommendation: r.qc_recommendation ?? r.qcRecommendation ?? "",
    primary_classification: primary
      ? normalizeClassificationCandidate(primary)
      : undefined,
    alternative_candidates: Array.isArray(alternatives)
      ? alternatives.map((c) => normalizeClassificationCandidate(c))
      : [],
  };
}

function parseJsonIfString(value: unknown): unknown {
  if (typeof value !== "string") return value;
  try {
    return JSON.parse(value);
  } catch {
    return value;
  }
}

export function normalizeTmfDocument<T>(raw: T): T {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return raw;
  const d = raw as Record<string, unknown>;
  if (
    !("studyId" in d) &&
    !("studyCode" in d) &&
    !("siteCode" in d) &&
    !("artifactCode" in d) &&
    !("createdAt" in d) &&
    !("contentChecksum" in d) &&
    !("objectKey" in d) &&
    !("metadataJson" in d) &&
    !("signatureManifestation" in d) &&
    !("redactionManifestJson" in d) &&
    !("isRedacted" in d) &&
    !("documentOwnerId" in d) &&
    typeof d.metadata_json !== "string" &&
    typeof d.signature_manifestation !== "string" &&
    typeof d.redaction_manifest_json !== "string"
  ) {
    return raw;
  }
  let parsedMeta = parseJsonIfString(d.metadata_json ?? d.metadataJson ?? null);
  if (
    parsedMeta &&
    typeof parsedMeta === "object" &&
    "document_intelligence" in (parsedMeta as Record<string, unknown>)
  ) {
    const metaObj = parsedMeta as Record<string, unknown>;
    parsedMeta = {
      ...metaObj,
      document_intelligence: normalizeIntelligenceReport(
        metaObj.document_intelligence
      ),
    };
  }
  const parsedSignature = parseJsonIfString(
    d.signature_manifestation ?? d.signatureManifestation ?? null
  );
  const parsedRedaction = parseJsonIfString(
    d.redaction_manifest_json ?? d.redactionManifestJson ?? null
  );
  return {
    ...d,
    id: d.id,
    study_id: d.study_id ?? d.studyCode ?? d.studyId ?? "",
    site_id: d.site_id ?? d.siteCode ?? d.siteId ?? null,
    zone: d.zone,
    section: d.section,
    artifact_code: d.artifact_code ?? d.artifactCode ?? "",
    artifact_type: d.artifact_type ?? d.artifactType ?? "",
    filename: d.filename,
    mime_type: d.mime_type ?? d.mimeType ?? "application/pdf",
    object_key: d.object_key ?? d.objectKey ?? null,
    content_checksum: d.content_checksum ?? d.contentChecksum ?? null,
    created_at: d.created_at ?? d.createdAt ?? "",
    created_by: d.created_by ?? d.createdBy ?? "",
    version_index: d.version_index ?? d.versionIndex ?? 1,
    status: d.status,
    approval_status: d.approval_status ?? d.approvalStatus ?? d.status,
    reason_for_change: d.reason_for_change ?? d.reasonForChange ?? "",
    signer: d.signer ?? null,
    signing_timestamp: d.signing_timestamp ?? d.signingTimestamp ?? null,
    is_redacted: Boolean(d.is_redacted ?? d.isRedacted ?? false),
    document_owner_id: d.document_owner_id ?? d.documentOwnerId ?? null,
    redaction_source_id: d.redaction_source_id ?? d.redactionSourceId ?? null,
    signature_manifestation: parsedSignature,
    redaction_manifest_json: parsedRedaction,
    metadata_json: parsedMeta,
  } as unknown as T;
}

export function normalizeQcStagingItem<T>(raw: T): T {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return raw;
  const item = raw as Record<string, unknown>;
  return {
    ...item,
    document_id: item.document_id ?? item.documentId ?? "",
    study_id: item.study_id ?? item.studyId ?? "",
    site_id: item.site_id ?? item.siteId ?? null,
    filename: item.filename ?? "",
    status: item.status ?? "TECHNICAL_QC",
    staged_at: item.staged_at ?? item.stagedAt ?? "",
    staged_by: item.staged_by ?? item.stagedBy ?? "",
    qc_assigned_to: item.qc_assigned_to ?? item.qcAssignedTo ?? null,
    discrepancy_notes: item.discrepancy_notes ?? item.discrepancyNotes ?? [],
    intelligence_report: normalizeIntelligenceReport(
      item.intelligence_report ?? item.intelligenceReport
    ),
  } as unknown as T;
}
