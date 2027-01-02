export const AUDITOR_PORTAL_TABS = [
  {
    id: "binders",
    label: "Inspection Binders",
    dataTestid: "tab-inspection-binders",
  },
  {
    id: "checkpoints",
    label: "Signed Checkpoints",
    dataTestid: "tab-signed-checkpoints",
  },
  {
    id: "legal-holds",
    label: "Legal Holds & Dispositions",
    dataTestid: "tab-legal-holds",
  },
];

export const INSPECTION_BINDER_COLUMNS = [
  {
    key: "binder_code",
    label: "Binder Code",
    cardRole: "identifier" as const,
  },
  { key: "format", label: "Format" },
  { key: "scope", label: "Scope" },
  {
    key: "is_study_locked",
    label: "Lock State",
    cardRole: "status" as const,
  },
  { key: "signer_display_name", label: "Signed By" },
  { key: "assembled_at_utc", label: "Sealed At (UTC / Local)" },
  { key: "actions", label: "Actions", align: "right" as const },
];

export function formatBinderSealedAt(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return iso;
  const utc = parsed.toISOString().replace("T", " ").slice(0, 16) + " UTC";
  try {
    const localTime = new Intl.DateTimeFormat("en-US", {
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
      timeZoneName: "short",
    }).format(parsed);
    return `${utc} / ${localTime}`;
  } catch {
    return utc;
  }
}
