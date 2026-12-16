import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import type {
  KernelObservation,
  KernelOrganizationSummary,
  KernelProtocolVersion,
  KernelSiteSummary,
  KernelStudySummary,
} from "../../api/kernelApi";

export type {
  EcrfForm,
  KernelObservation,
  KernelOrganizationSummary,
  KernelProtocolVersion,
  KernelSiteSummary,
  KernelStudySummary,
  SubjectSummary,
};

export interface StudyQuery {
  stage?: string;
  section?: string;
  status?: string;
  owner?: string;
  origin?: string;
  priority?: string;
  escalated?: string;
  assignee?: string;
  site?: string;
  q?: string;
  subject?: string;
  changed?: string;
  version?: string;
  node?: string;
  participant?: string;
  form?: string;
  item?: string;
  spec?: string;
  visit?: string;
  observation?: string;
  proposal?: string;
  ask?: string;
}

export interface WorkspaceBranchSnapshot {
  key: string;
  groupKey: string;
  depth: number;
  targets: Array<string | (() => HTMLElement | null)>;
  subjectCode: string;
  formId: string;
  isNewForm: boolean;
  specId: string;
  visitId: string;
  highlightItemId: string;
}

export const SECTION_HEADING_TARGETS: Record<string, string[]> = {
  participants: ["#participants-title"],
  "protocol-versions": ["#protocol-versions-title"],
  "schedule-of-activities": ["#schedule-of-activities-title"],
  sites: ["#sites-section-title", "#study-sites-title"],
  "site-activation": ["#site-activation-title"],
  "startup-greenlight": ["#ctms-greenlight-title"],
  "site-milestones": ["#ctms-milestones-title"],
  delegation: ["#ctms-delegation-title"],
  "monitoring-visits": ["#ctms-monitoring-title"],
  supply: ["#rtsm-supply-title"],
  documents: [
    "#document-grid-heading",
    "#cra-qc-queue-heading",
    "#btn-etmf-tab-binder",
  ],
  training: ["#study-training-title"],
  queries: ["#study-queries-title"],
  locks: ["#study-locks-title"],
  validation: ["#study-validation-title"],
  exports: ["#study-exports-title"],
};

export function single(value: unknown): string {
  return typeof value === "string" ? value : "";
}

export function queryEnum(value: unknown, allowed: readonly string[]): string {
  const clean = single(value).toLowerCase();
  return allowed.includes(clean) ? clean : "";
}

export function formatFormLabel(form: EcrfForm): string {
  const title = form.collection_title || form.collection_spec_id;
  return form.planned_activity_id
    ? `${title} · ${form.planned_activity_id}`
    : title;
}

export function participantMatchesActiveSite(
  participant: Pick<SubjectSummary, "site_id"> | null | undefined,
  targetSite: string
): boolean {
  const activeSite = (targetSite || "").trim();
  const participantSite = (participant?.site_id || "").trim();
  if (!activeSite || !participantSite) return true;
  return participantSite.toUpperCase() === activeSite.toUpperCase();
}
