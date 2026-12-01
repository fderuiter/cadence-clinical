import type { RouteLocationRaw } from "vue-router";
import {
  buildScopedStudyLocation,
  type WorkspaceScopeSnapshot,
} from "./palette";

function resolvePeekWorkspaceAction(
  studyCode: string,
  rawKind: string,
  id: string,
  currentScope?: Partial<WorkspaceScopeSnapshot> | null
): { to: RouteLocationRaw; label: string; kind: string } | null {
  const kind = rawKind.toLowerCase();
  const canonicalRef = `${kind}:${id}`;
  switch (kind) {
    case "collection_instance":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { stage: "conduct", node: "", form: canonicalRef },
          currentScope
        ),
        label: "Open form workspace",
        kind,
      };
    case "observation":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { stage: "conduct", node: "", observation: canonicalRef },
          currentScope
        ),
        label: "Open observation",
        kind,
      };
    case "validation_finding":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { stage: "data", section: "validation", node: "" },
          currentScope
        ),
        label: "Open validation workspace",
        kind,
      };
    case "study_site":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { stage: "conduct", section: "sites", node: "" },
          currentScope
        ),
        label: "Open study sites",
        kind,
      };
    case "assertion":
    case "attestation":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { stage: "data", section: "locks", node: "" },
          currentScope
        ),
        label: "Open closeout & locks",
        kind,
      };
    case "proposal":
      return {
        to: buildScopedStudyLocation(
          studyCode,
          { node: "", proposal: canonicalRef },
          currentScope
        ),
        label: "Open proposal review",
        kind,
      };
    default:
      return null;
  }
}

export interface EntityPeekResolution {
  nodeRef: string;
  kind: string;
  title: string;
  summary: string;
  fullViewLocation: RouteLocationRaw | null;
  contextLinkLocation?: RouteLocationRaw | null;
  contextLinkLabel?: string | null;
  contextLinkTestId?: string | null;
}

export interface ResolveEntityPeekOptions {
  studyCode?: string;
  workspaceScope?: Partial<WorkspaceScopeSnapshot> | null;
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
  const kind = m ? m[1] : "entity";
  const id = m ? m[2] : raw;
  const version = m && m[3] ? Number(m[3]) : null;
  const shortId = /^[0-9a-f-]{32,36}$/i.test(id) ? id.slice(0, 8) : id;

  const explicitCanvasStudy = (
    options?.studyCode ||
    options?.workspaceScope?.studyCode ||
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
      siteId:
        preservedQuery.site ||
        preservedQuery.siteId ||
        preservedQuery.site_id ||
        "",
      subjectCode:
        preservedQuery.subjectId ||
        preservedQuery.subject_id ||
        preservedQuery.subject ||
        "",
      participantRef:
        preservedQuery.participant || preservedQuery.participantId || "",
      versionParam: preservedQuery.version || "",
    };

  const isParticipantKind = kind === "enrollment" || kind === "participant";
  const isProtocolVersionKind = kind === "protocol_version";

  let fullViewLocation: RouteLocationRaw;
  let contextLinkLocation: RouteLocationRaw | null = null;
  let contextLinkLabel: string | null = null;
  let contextLinkTestId: string | null = null;
  let summary =
    "Referenced Clinical Kernel evidence record inspected without leaving your active workspace scope.";

  if (explicitCanvasStudy) {
    if (isParticipantKind) {
      fullViewLocation = buildScopedStudyLocation(
        explicitCanvasStudy,
        {
          stage: "conduct",
          participant: raw,
          node: "",
        },
        fallbackScope
      );
      contextLinkLabel = "Open participant in Conduct";
      contextLinkTestId = "entity-peek-conduct-link";
      summary =
        "Participant enrollment record inspected without resetting your active simulation or Design workspace.";
    } else if (isProtocolVersionKind) {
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
      const workspaceAction = resolvePeekWorkspaceAction(
        explicitCanvasStudy,
        kind,
        id,
        fallbackScope
      );
      if (workspaceAction) {
        contextLinkLocation = workspaceAction.to;
        contextLinkLabel = workspaceAction.label;
        contextLinkTestId = `entity-peek-workspace-${workspaceAction.kind}`;
      }
    }
  } else {
    fullViewLocation = {
      path: "/studies",
      query: { ...preservedQuery, peekRef: raw },
    };
  }

  return {
    nodeRef: raw,
    kind,
    title: `${kind.replace(/_/g, " ")} ${shortId}${version ? ` v${version}` : ""}`,
    summary,
    fullViewLocation,
    contextLinkLocation,
    contextLinkLabel,
    contextLinkTestId,
  };
}
