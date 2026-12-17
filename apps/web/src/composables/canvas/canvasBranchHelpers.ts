import {
  SECTION_HEADING_TARGETS,
  type WorkspaceBranchSnapshot,
} from "./canvasQueryTypes";
import type { CanvasRouteState } from "./useCanvasRouteState";

type BranchBase = Omit<
  WorkspaceBranchSnapshot,
  "key" | "groupKey" | "depth" | "targets"
>;

function escapeId(id: string): string {
  if (typeof CSS !== "undefined" && typeof CSS.escape === "function") {
    return `#${CSS.escape(id)}`;
  }
  return `#${id.replace(/([^\w-])/g, "\\$1")}`;
}

export function captureElementTriggerSelector(
  el: Element | null
): string | null {
  if (!el || typeof document === "undefined") return null;
  const workspace = document.getElementById("canvas-workspace");
  const interactive = el.closest?.("a, button, [role='button']") ?? el;
  if (!workspace || !workspace.contains(interactive)) return null;
  const rawId = interactive.getAttribute("id");
  if (rawId) return escapeId(rawId);
  const testId = interactive.getAttribute("data-testid");
  return testId ? `[data-testid="${testId.replace(/"/g, '\\"')}"]` : null;
}

function buildFormBranch(
  code: string,
  state: CanvasRouteState,
  base: BranchBase
): WorkspaceBranchSnapshot {
  if (
    state.isNewForm.value &&
    state.recordRef.value &&
    !state.recordParticipant.value
  ) {
    const isLoading = state.isRecordParticipantLoading.value;
    return {
      key: `study:${code}:form:${isLoading ? "record-loading" : "record-not-loaded"}`,
      groupKey: `study:${code}:form`,
      depth: 3,
      targets: [isLoading ? "#record-loading" : "#record-not-loaded"],
      ...base,
    };
  }
  const formTargetKey = state.openFormId.value
    ? state.openFormId.value
    : `new:spec:${state.initialSpecId.value || "none"}:visit:${state.initialVisitId.value || "none"}`;
  const preselected =
    state.isNewForm.value && Boolean(state.initialSpecId.value)
      ? ["#ecrf-collected-at"]
      : [];
  return {
    key: `study:${code}:form:${formTargetKey}`,
    groupKey: `study:${code}:form`,
    depth: 3,
    targets: [
      ...(state.highlightItemQuery.value
        ? [`#ecrf-item-${state.highlightItemQuery.value}`]
        : []),
      ...preselected,
      "#canvas-form-workspace-title",
    ],
    ...base,
  };
}

function buildRecordBranch(
  code: string,
  recId: string,
  state: CanvasRouteState,
  base: BranchBase
): WorkspaceBranchSnapshot {
  if (state.recordParticipant.value) {
    return {
      key: `study:${code}:record:${recId}:ready`,
      groupKey: `study:${code}:record:${recId}`,
      depth: 2,
      targets: ["#participant-record-title"],
      ...base,
    };
  }
  const isLoading = state.isRecordParticipantLoading.value;
  return {
    key: `study:${code}:record:${recId}:${isLoading ? "loading" : "missing"}`,
    groupKey: `study:${code}:record:${recId}`,
    depth: 2,
    targets: [isLoading ? "#record-loading" : "#record-not-loaded"],
    ...base,
  };
}

export function resolveWorkspaceBranch(
  state: CanvasRouteState,
  isResolvingConductSubject: boolean
): WorkspaceBranchSnapshot {
  const code = state.studyCode.value;
  const base: BranchBase = {
    subjectCode: state.zoomParticipantCode.value,
    formId: state.openFormId.value || "",
    isNewForm: state.isNewForm.value,
    specId: state.initialSpecId.value,
    visitId: state.initialVisitId.value,
    highlightItemId: state.highlightItemQuery.value,
  };
  if (!code) {
    return {
      key: "open-study",
      groupKey: "open-study",
      depth: 0,
      targets: ["#canvas-study-title", "#open-study-code"],
      ...base,
    };
  }
  if (state.proposalRef.value) {
    return {
      key: `study:${code}:proposal:${state.proposalRef.value}`,
      groupKey: `study:${code}:proposal`,
      depth: 4,
      targets: ["#proposal-review-title", "#proposal-review-status"],
      ...base,
    };
  }
  if (state.openObservationRef.value) {
    return {
      key: `study:${code}:observation:${state.openObservationRef.value}`,
      groupKey: `study:${code}:observation`,
      depth: 4,
      targets: ["#observation-view-title"],
      ...base,
    };
  }
  if (state.hasOpenForm.value) return buildFormBranch(code, state, base);
  if (state.recordRef.value) {
    return buildRecordBranch(code, state.recordRef.value.id, state, base);
  }
  if (isResolvingConductSubject) {
    return {
      key: `study:${code}:resolving-subject`,
      groupKey: `study:${code}:resolving-subject`,
      depth: 2,
      targets: ["#record-loading"],
      ...base,
    };
  }
  if (!state.stage.value) {
    return {
      key: `study:${code}:home`,
      groupKey: `study:${code}:home`,
      depth: 1,
      targets: ["#study-pulse-title"],
      ...base,
    };
  }
  if (state.section.value?.id) {
    return {
      key: `study:${code}:section:${state.section.value.id}`,
      groupKey: `study:${code}:section:${state.section.value.id}`,
      depth: 1,
      targets: SECTION_HEADING_TARGETS[state.section.value.id] ?? [
        "#stage-overview-title",
      ],
      ...base,
    };
  }
  return {
    key: `study:${code}:stage:${state.stage.value.id}`,
    groupKey: `study:${code}:stage:${state.stage.value.id}`,
    depth: 1,
    targets: ["#stage-overview-title"],
    ...base,
  };
}

export function buildZoomOutSelectors(
  next: WorkspaceBranchSnapshot,
  prev: WorkspaceBranchSnapshot,
  savedBranchTriggers: Map<string, string>
): string[] {
  const selectors: string[] = [];
  const saved = savedBranchTriggers.get(next.groupKey);
  if (saved) selectors.push(saved);
  if (prev.formId) selectors.push(`#record-form-link-${prev.formId}`);
  if (prev.specId && prev.visitId) {
    selectors.push(`#matrix-open-${prev.specId}-${prev.visitId}`);
  } else if (prev.specId) {
    selectors.push(`#unscheduled-open-${prev.specId}`);
  }
  if (prev.highlightItemId && prev.depth === 4) {
    selectors.push(
      `#ecrf-item-observation-${prev.highlightItemId}`,
      `#ecrf-item-${prev.highlightItemId}`
    );
  }
  if (prev.subjectCode) selectors.push(`#participant-${prev.subjectCode}`);
  return selectors;
}
