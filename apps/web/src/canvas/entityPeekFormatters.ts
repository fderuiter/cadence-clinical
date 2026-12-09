import type { KernelZoomStep } from "../api/kernelApi";
import { participantStateLabel } from "./lifecycle";

export type PeekAccessState = "ok" | "masked" | "unauthorized";

export interface SubjectVisitRow {
  id: string;
  name: string;
  statusLabel: string;
  timestampLabel: string;
}

export interface SubjectAttentionItem {
  id: string;
  summary: string;
}

export interface SubjectPeekData {
  accessState: PeekAccessState;
  subjectCode: string;
  statusLabel: string;
  studyCode: string;
  siteCode: string;
  siteName: string;
  siteRef: string;
  timeZone: string;
  protocolVersion: string;
  visits: SubjectVisitRow[];
  openQueryCount: number;
  attentionSummary: string;
  attentionItems: SubjectAttentionItem[];
}

export interface SiteMonitoringRow {
  id: string;
  visitType: string;
  statusLabel: string;
  timestampLabel: string;
}

export interface SitePeekData {
  accessState: PeekAccessState;
  siteCode: string;
  siteName: string;
  statusLabel: string;
  studyCode: string;
  institutionName: string;
  institutionCode: string;
  country: string;
  timeZone: string;
  greenlightSummary: string;
  milestoneCount: number;
  completedMilestoneCount: number;
  monitoringVisits: SiteMonitoringRow[];
}

export interface ProtocolPeekData {
  accessState: PeekAccessState;
  title: string;
  versionLabel: string;
  statusLabel: string;
  studyCode: string;
  amendmentIntent: string;
  withdrawalReason: string;
  parentVersionRef: string;
  parentVersionLabel: string;
  formCount: number | null;
  itemCount: number | null;
  timeZone: string;
}

export interface GenericPeekData {
  accessState: PeekAccessState;
  title: string;
  kindLabel: string;
  statusLabel: string;
  studyCode: string;
  siteCode: string;
}

export type EntityPeekPayload =
  | { category: "subject"; data: SubjectPeekData }
  | { category: "site"; data: SitePeekData }
  | { category: "protocol"; data: ProtocolPeekData }
  | { category: "generic"; data: GenericPeekData };

const COUNTRY_DEFAULT_TIMEZONES: Readonly<Record<string, string>> = {
  US: "America/New_York",
  USA: "America/New_York",
  CA: "America/Toronto",
  GB: "Europe/London",
  UK: "Europe/London",
  DE: "Europe/Berlin",
  FR: "Europe/Paris",
  NL: "Europe/Amsterdam",
  ES: "Europe/Madrid",
  IT: "Europe/Rome",
  JP: "Asia/Tokyo",
  AU: "Australia/Sydney",
};

export function resolveSiteTimeZone(country?: string | null): string {
  const code = (country || "").trim().toUpperCase();
  if (code && COUNTRY_DEFAULT_TIMEZONES[code]) {
    return COUNTRY_DEFAULT_TIMEZONES[code];
  }
  try {
    const resolved = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (resolved && resolved.includes("/")) {
      return resolved;
    }
  } catch {
    // Fallback when Intl timezone resolution is unavailable
  }
  return "America/New_York";
}

export function formatClinicalTimestampWithZone(
  value: string | null | undefined,
  timeZone: string
): string {
  const clean = (value || "").trim();
  const tz = (timeZone || "UTC").trim() || "UTC";
  if (!clean) return `Date pending (${tz})`;
  const isDateOnly = /^\d{4}-\d{2}-\d{2}$/.test(clean);
  const parsed = new Date(isDateOnly ? `${clean}T12:00:00Z` : clean);
  if (Number.isNaN(parsed.getTime())) {
    return `${clean} (${tz})`;
  }
  try {
    if (isDateOnly) {
      const formatted = new Intl.DateTimeFormat("en-US", {
        timeZone: tz,
        month: "short",
        day: "2-digit",
        year: "numeric",
      }).format(parsed);
      return `${formatted} (${tz})`;
    }
    const formatted = new Intl.DateTimeFormat("en-US", {
      timeZone: tz,
      month: "short",
      day: "2-digit",
      year: "numeric",
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
      timeZoneName: "short",
    }).format(parsed);
    return `${formatted} (${tz})`;
  } catch {
    return `${clean} (${tz})`;
  }
}

export function isAccessDeniedError(err: unknown): boolean {
  if (!err || typeof err !== "object") return false;
  const status = Number(
    (err as { status?: unknown; response?: { status?: unknown } }).status ??
      (err as { response?: { status?: unknown } }).response?.status ??
      0
  );
  return status === 401 || status === 403;
}

export function humanizeStatus(raw: string | null | undefined): string {
  const clean = (raw || "").trim();
  if (!clean) return "Active";
  const mapped = participantStateLabel(clean);
  if (mapped && mapped !== clean) return mapped;
  return clean
    .replace(/[_-]+/g, " ")
    .toLowerCase()
    .replace(/^\w/, (c) => c.toUpperCase());
}

export function humanizeWindowStatus(raw: string | null | undefined): string {
  const clean = (raw || "").trim().toLowerCase();
  if (!clean) return "Scheduled";
  if (clean.includes("complete")) return "Completed";
  if (clean.includes("overdue") || clean.includes("late")) return "Overdue";
  if (clean.includes("due") || clean.includes("open")) return "Due";
  if (clean.includes("upcoming") || clean.includes("scheduled")) {
    return "Scheduled";
  }
  return humanizeStatus(raw);
}

export function findZoomStep(
  steps: KernelZoomStep[] | null,
  level: string
): KernelZoomStep | undefined {
  return steps?.find((step) => step.level === level && !step.mask);
}

export function stripVersion(ref: string): string {
  return (ref || "").trim().split("@")[0] || "";
}

export function restrictedSubject(
  accessState: PeekAccessState,
  studyCode: string
): SubjectPeekData {
  return {
    accessState,
    subjectCode: "Restricted participant",
    statusLabel: "Restricted",
    studyCode,
    siteCode: "",
    siteName: "",
    siteRef: "",
    timeZone: resolveSiteTimeZone(null),
    protocolVersion: "",
    visits: [],
    openQueryCount: 0,
    attentionSummary: "",
    attentionItems: [],
  };
}

export function restrictedSite(
  accessState: PeekAccessState,
  studyCode: string
): SitePeekData {
  return {
    accessState,
    siteCode: "Restricted site",
    siteName: "",
    statusLabel: "Restricted",
    studyCode,
    institutionName: "",
    institutionCode: "",
    country: "",
    timeZone: resolveSiteTimeZone(null),
    greenlightSummary: "",
    milestoneCount: 0,
    completedMilestoneCount: 0,
    monitoringVisits: [],
  };
}

export function restrictedProtocol(
  accessState: PeekAccessState,
  studyCode: string
): ProtocolPeekData {
  return {
    accessState,
    title: "Restricted protocol version",
    versionLabel: "",
    statusLabel: "Restricted",
    studyCode,
    amendmentIntent: "",
    withdrawalReason: "",
    parentVersionRef: "",
    parentVersionLabel: "",
    formCount: null,
    itemCount: null,
    timeZone: resolveSiteTimeZone(null),
  };
}
