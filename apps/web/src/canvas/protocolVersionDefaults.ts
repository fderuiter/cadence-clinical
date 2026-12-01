import { isMasked, type KernelProtocolVersion } from "../api/kernelApi";
import { formatNodeRef, parseNodeRef, type NodeRef } from "./nodeRef";

export function parseProtocolVersionQuery(value: unknown): NodeRef | null {
  const parsed = parseNodeRef(value);
  return parsed?.kind === "protocol_version" ? parsed : null;
}

export function formatProtocolVersionQuery(value: unknown): string {
  const parsed = parseProtocolVersionQuery(value);
  return parsed ? formatNodeRef(parsed) : "";
}

/**
 * Shared default protocol version selector across Protocol versions and
 * Schedule of activities: prefers the first visible Approved baseline,
 * falling back to the newest visible version (e.g. Draft v1 before first approval).
 */
export function pickDefaultProtocolVersionRef(
  versions: readonly KernelProtocolVersion[]
): string {
  const visible = versions.filter((v) => Boolean(v.ref) && !isMasked(v));
  const approved = visible.find((v) => v.status === "Approved");
  return approved?.ref ?? visible[0]?.ref ?? "";
}
