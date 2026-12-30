import type { ClinicalDataTableColumn } from "ui/components";

export const deliveryColumns: ClinicalDataTableColumn[] = [
  { key: "event_type", label: "Event", rowHeader: true, cardRole: "title" },
  { key: "endpoint", label: "Recipient" },
  { key: "channel_kind", label: "Channel" },
  { key: "status", label: "Outcome", cardRole: "status" },
  { key: "attempts", label: "Attempts", align: "right", mono: true },
  { key: "next_attempt_at", label: "Next Retry / Last Attempt", mono: true },
  { key: "last_error", label: "Last Error" },
];

export const quarantineColumns: ClinicalDataTableColumn[] = [
  {
    key: "stream_key",
    label: "Aggregate Stream",
    rowHeader: true,
    cardRole: "title",
  },
  { key: "event_type", label: "Event" },
  { key: "attempts", label: "Attempts", align: "right", mono: true },
  { key: "reason", label: "Quarantine Reason" },
  { key: "quarantined_at", label: "Quarantined At", mono: true },
  { key: "action", label: "Action", cardRole: "actions" },
];

export function extractStatus(err: unknown): number | null {
  if (!err || typeof err !== "object") return null;
  const candidate = err as { status?: unknown; statusCode?: unknown };
  if (typeof candidate.status === "number") return candidate.status;
  if (typeof candidate.statusCode === "number") return candidate.statusCode;
  return null;
}

export function formatEventLabel(eventType: string): string {
  const known: Record<string, string> = {
    EconsentReconsentRequired: "eConsent Re-consent Required",
    ProtocolAmendmentPublished: "Protocol Amendment Published",
    QueryOpened: "Query Opened (Folio eCRF)",
  };
  if (known[eventType]) return known[eventType];
  return eventType.replace(/([a-z])([A-Z])/g, "$1 $2");
}

export function formatChannelLabel(channelKind: string): string {
  if (channelKind === "InProcess") return "In-Process";
  return channelKind;
}

export function formatOutcomeLabel(status: string): string {
  const labels: Record<string, string> = {
    Delivered: "Delivered",
    RetryScheduled: "Retry Scheduled",
    FailedTerminal: "Failed",
    Pending: "Pending",
    Claimed: "In Progress",
  };
  return labels[status] ?? status;
}

export function outcomeClass(status: string): string {
  if (status === "Delivered") return "outcome-delivered";
  if (status === "RetryScheduled") return "outcome-retry";
  if (status === "FailedTerminal") return "outcome-failed";
  return "outcome-pending";
}

export function formatRecipientLabel(endpoint: string): string {
  if (!endpoint.startsWith("http")) return endpoint;
  try {
    const parsed = new URL(endpoint);
    return parsed.hostname;
  } catch {
    return endpoint;
  }
}

export function formatStreamLabel(streamKey: string): string {
  return streamKey.replace(/:/g, " / ");
}

export function formatQuarantineReason(reason: string): string {
  const labels: Record<string, string> = {
    MaxAttemptsExceeded: "Max Attempts Exceeded",
    PoisonConsumerError: "Consumer Rejection",
    MalformedEnvelope: "Malformed Event Envelope",
  };
  return labels[reason] ?? reason;
}
