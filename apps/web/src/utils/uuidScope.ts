const UUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

export function isUuidLike(value: unknown): value is string {
  return typeof value === "string" && UUID_REGEX.test(value.trim());
}

export function pickFirstUuid(candidates: ReadonlyArray<unknown>): string {
  for (const candidate of candidates) {
    const text = Array.isArray(candidate) ? candidate[0] : candidate;
    if (isUuidLike(text)) {
      return text.trim();
    }
  }
  return "";
}
