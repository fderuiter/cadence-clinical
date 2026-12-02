import type { RouteLocationRaw } from "vue-router";
import { formatNodeRef, parseNodeRef } from "./nodeRef";
import {
  buildScopedStudyLocation,
  type WorkspaceScopeSnapshot,
} from "./paletteScope";

export function resolveInspectorNodeWorkspaceLocation(
  studyCode: string | null | undefined,
  nodeRef: string | null | undefined,
  currentScope?: Partial<WorkspaceScopeSnapshot> | null
): { to: RouteLocationRaw; label: string } | null {
  const code = studyCode?.trim() ?? "";
  const parsed = parseNodeRef(nodeRef ?? "");
  if (!code || !parsed) return null;

  switch (parsed.kind) {
    case "collection_instance":
      return {
        to: buildScopedStudyLocation(
          code,
          {
            stage: "conduct",
            node: "",
            form: formatNodeRef({
              kind: "collection_instance",
              id: parsed.id,
            }),
          },
          currentScope
        ),
        label: "Open form workspace",
      };
    case "observation":
      return {
        to: buildScopedStudyLocation(
          code,
          {
            stage: "conduct",
            node: "",
            observation: formatNodeRef({ kind: "observation", id: parsed.id }),
          },
          currentScope
        ),
        label: "Open observation",
      };
    case "enrollment":
      return {
        to: buildScopedStudyLocation(
          code,
          {
            stage: "conduct",
            node: "",
            participant: formatNodeRef({ kind: "enrollment", id: parsed.id }),
          },
          currentScope
        ),
        label: "Open participant's data",
      };
    case "validation_finding":
      return {
        to: buildScopedStudyLocation(
          code,
          { stage: "data", section: "validation", node: "" },
          currentScope
        ),
        label: "Open validation workspace",
      };
    case "study_site":
      return {
        to: buildScopedStudyLocation(
          code,
          { stage: "conduct", section: "sites", node: "" },
          currentScope
        ),
        label: "Open study sites",
      };
    case "assertion":
    case "attestation":
      return {
        to: buildScopedStudyLocation(
          code,
          { stage: "data", section: "locks", node: "" },
          currentScope
        ),
        label: "Open closeout & locks",
      };
    case "proposal":
      return {
        to: buildScopedStudyLocation(
          code,
          {
            node: "",
            proposal: formatNodeRef({ kind: "proposal", id: parsed.id }),
          },
          currentScope
        ),
        label: "Open proposal review",
      };
    default:
      return null;
  }
}
