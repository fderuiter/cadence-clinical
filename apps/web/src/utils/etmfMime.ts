/**
 * Resolves the canonical regulatory eTMF MIME type from a filename extension
 * when browser File.type or caller-provided MIME metadata is empty.
 */
export function inferRegulatedDocumentMimeType(
  filename: unknown,
  rawMimeType?: unknown
): string {
  const declared = typeof rawMimeType === "string" ? rawMimeType.trim() : "";
  if (declared.length > 0) {
    return declared;
  }
  const lowerName =
    typeof filename === "string" ? filename.trim().toLowerCase() : "";
  if (lowerName.endsWith(".txt")) {
    return "text/plain";
  }
  if (lowerName.endsWith(".doc")) {
    return "application/msword";
  }
  if (lowerName.endsWith(".docx")) {
    return "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
  }
  return "application/pdf";
}
