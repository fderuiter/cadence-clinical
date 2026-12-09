import type { RouteLocationRaw } from "vue-router";
import {
  buildScopedStudyLocation,
  type WorkspaceScopeSnapshot,
} from "./paletteScope";

export type EntityPeekCategory = "subject" | "site" | "protocol" | "generic";

export interface EntityPeekResolution {
  nodeRef: string;
  kind: string;
  entityCategory: EntityPeekCategory;
  title: string;
  kindLabel: string;
  summary: string;
  fullViewLocation: RouteLocationRaw | null;
  contextLinkLabel?: string | null;
  contextLinkTestId?: string | null;
}

export interface ResolveEntityPeekOptions {
  studyCode?: string;
  siteCode?: string;
  workspaceScope?: Partial<WorkspaceScopeSnapshot> | null;
}

const RAW_NODEREF_RE = /^[a-z0-9_]+:[^@\s]+(?:@\d+)?$/i;
const RAW_UUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const HEX_ID_RE = /^[0-9a-f-]{32,36}$/i;

export function isRawIdentifier(value: string | null | undefined): boolean {
  const clean = (value || "").trim();
  if (!clean) return false;
  return (
    RAW_NODEREF_RE.test(clean) ||
    RAW_UUID_RE.test(clean) ||
    HEX_ID_RE.test(clean)
  );
}

export function sanitizeDisplayLabel(
  candidate: string | null | undefined,
  fallback: string
): string {
  const clean = (candidate || "").trim();
  if (!clean || clean.startsWith("masked:") || isRawIdentifier(clean)) {
    return fallback;
  }
  return clean;
}

function humanizeKind(kind: string): string {
  if (!kind) return "Clinical record";
  switch (kind) {
    case "enrollment":
    case "participant":
      return "Participant";
    case "study_site":
    case "site":
      return "Investigational site";
    case "protocol_version":
      return "Protocol version";
    case "form_query":
      return "Data query";
    case "validation_finding":
      return "Validation finding";
    case "collection_instance":
      return "Case report form";
    case "qualification_requirement":
      return "Qualification requirement";
    default: {
      const spaced = kind.replace(/_/g, " ");
      return spaced.charAt(0).toUpperCase() + spaced.slice(1);
    }
  }
}

export function classifyEntityKind(kind: string): EntityPeekCategory {
  if (kind === "enrollment" || kind === "participant") return "subject";
  if (kind === "site" || kind === "study_site") return "site";
  if (kind === "protocol_version") return "protocol";
  return "generic";
}

export function resolveEntityPeek(
  nodeRef: string,
  currentQuery: Record<string, unknown> = {},
  options?: ResolveEntityPeekOptions
): EntityPeekResolution {
  const raw = (nodeRef || "").trim();
  const preservedQuery: Record<string, string> = {};
  for (const key of [
    "studyId",
    "study_id",
    "study",
    "siteId",
    "site_id",
    "site",
    "subjectId",
    "subject_id",
    "subject",
    "participant",
    "participantId",
    "version",
    "visitId",
    "visit_id",
  ]) {
    const val = currentQuery[key];
    if (typeof val === "string" && val.length > 0) {
      preservedQuery[key] = val;
    }
  }
  const m = /^([a-z0-9_]+):([^@]+)(?:@(\d+))?$/i.exec(raw);
  const kind = m ? m[1].toLowerCase() : "entity";
  const id = m ? m[2] : raw;
  const entityCategory = classifyEntityKind(kind);
  const kindLabel = humanizeKind(kind);

  const explicitCanvasStudy = (
    options?.studyCode ||
    options?.workspaceScope?.studyCode ||
    ""
  ).trim();
  const explicitSiteCode = (
    options?.siteCode ||
    options?.workspaceScope?.siteId ||
    preservedQuery.site ||
    preservedQuery.siteId ||
    preservedQuery.site_id ||
    ""
  ).trim();
  const stage =
    typeof currentQuery.stage === "string" && currentQuery.stage.trim()
      ? currentQuery.stage.trim()
      : undefined;
  const section =
    typeof currentQuery.section === "string" && currentQuery.section.trim()
      ? currentQuery.section.trim()
      : undefined;

  const fallbackScope: Partial<WorkspaceScopeSnapshot> =
    options?.workspaceScope ?? {
      studyCode: explicitCanvasStudy,
      siteId: explicitSiteCode,
      subjectCode:
        preservedQuery.subjectId ||
        preservedQuery.subject_id ||
        preservedQuery.subject ||
        "",
      participantRef:
        preservedQuery.participant || preservedQuery.participantId || "",
      versionParam: preservedQuery.version || "",
    };

  let fullViewLocation: RouteLocationRaw;
  let contextLinkLabel: string | null = null;
  let contextLinkTestId: string | null = null;
  let summary =
    "Referenced clinical record inspected without leaving your active workspace scope.";

  if (explicitCanvasStudy) {
    if (entityCategory === "subject") {
      fullViewLocation = buildScopedStudyLocation(
        explicitCanvasStudy,
        {
          stage: "conduct",
          participant: raw,
          ...(explicitSiteCode ? { site: explicitSiteCode } : {}),
          node: "",
        },
        fallbackScope
      );
      contextLinkLabel = "Open participant in Conduct";
      contextLinkTestId = "entity-peek-conduct-link";
      summary =
        "Participant enrollment record inspected without resetting your active workspace filters.";
    } else if (entityCategory === "site") {
      const targetStage = kind === "study_site" ? "start" : "conduct";
      const targetSection = kind === "study_site" ? "site-activation" : "sites";
      fullViewLocation = buildScopedStudyLocation(
        explicitCanvasStudy,
        {
          stage: targetStage,
          section: targetSection,
          ...(explicitSiteCode ? { site: explicitSiteCode } : {}),
          node: raw,
        },
        fallbackScope
      );
      contextLinkLabel = "Open site activation";
      contextLinkTestId = "entity-peek-site-activation-link";
      summary =
        "Investigational site record inspected without leaving your active study context.";
    } else if (entityCategory === "protocol") {
      const targetDesignSection =
        section === "schedule-of-activities"
          ? "schedule-of-activities"
          : "protocol-versions";
      fullViewLocation = buildScopedStudyLocation(
        explicitCanvasStudy,
        {
          stage: "design",
          section: targetDesignSection,
          version: raw,
          node: raw,
        },
        fallbackScope
      );
      contextLinkLabel = "Switch to this protocol version";
      contextLinkTestId = "entity-peek-switch-version";
      summary =
        "Protocol version record inspected without overwriting your active schedule matrix.";
    } else {
      fullViewLocation = buildScopedStudyLocation(
        explicitCanvasStudy,
        {
          stage,
          section,
          node: raw,
        },
        fallbackScope
      );
    }
  } else if (entityCategory === "site" && explicitSiteCode) {
    fullViewLocation = {
      name: "study",
      query: { site: explicitSiteCode },
    };
    contextLinkLabel = "Open site activation";
    contextLinkTestId = "entity-peek-site-activation-link";
  } else {
    fullViewLocation = {
      path: "/studies",
      query: { ...preservedQuery, peekRef: raw },
    };
  }

  const safeTitle = !isRawIdentifier(id) ? id : kindLabel;

  return {
    nodeRef: raw,
    kind,
    entityCategory,
    title: safeTitle,
    kindLabel,
    summary,
    fullViewLocation,
    contextLinkLabel,
    contextLinkTestId,
  };
}
