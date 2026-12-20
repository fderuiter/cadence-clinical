export function createProductIdempotencyKey(prefix: string): string {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `${prefix}-${crypto.randomUUID()}`;
  }
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export function buildProductGovernanceHeaders(
  reasonForChange: string,
  idempotencyKey: string,
  sigToken?: string
): Record<string, string> {
  const headers: Record<string, string> = {
    "X-Change-Reason": reasonForChange.trim(),
    "Idempotency-Key": idempotencyKey.trim(),
  };
  if (sigToken && sigToken.trim()) {
    headers["X-Sig-Token"] = sigToken.trim();
  }
  return headers;
}
