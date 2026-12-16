import { nextTick, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import type { SubjectSummary } from "../../api/executionApi";
import type { KernelProtocolVersion } from "../../api/kernelApi";
import { parseNodeRef } from "../../canvas/nodeRef";
import { executePaletteTarget, type PaletteTarget } from "../../canvas/palette";
import type { StudyQueriesFilterState } from "../../components/canvas/QueriesSection.vue";
import type {
  SoaContextSnapshot,
  SoaSelectionPayload,
} from "../../components/canvas/soaInspectorContext";
import {
  participantNodeRef,
  type InspectorVerbRequest,
} from "../../stores/studyCanvas";
import {
  isSubjectCompatibleWithSite,
  syncWorkspaceScope,
} from "../../stores/workspaceScope";
import { participantMatchesActiveSite, single } from "./canvasQueryTypes";
import type { CanvasInspectorHandle } from "./useCanvasViewportLayout";
import type { useCanvasLocationBuilders } from "./useCanvasLocationBuilders";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";

export type CanvasLocationBuilders = ReturnType<
  typeof useCanvasLocationBuilders
>;

export interface UseCanvasNavigationOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  canvas: StudyCanvasStore;
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  paletteOpen: Ref<boolean>;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  soaSnapshot: Ref<SoaContextSnapshot>;
  focusedSoaCell: Ref<{ visitId: string | null; specId: string | null } | null>;
  setDirectInspectedVersion: (version: KernelProtocolVersion) => void;
  awaitActiveVersionLoad: () => Promise<void>;
}

export function useCanvasNavigation(options: UseCanvasNavigationOptions) {
  const {
    route,
    router,
    canvas,
    state,
    locations,
    paletteOpen,
    inspectorRef,
    soaSnapshot,
    focusedSoaCell,
    setDirectInspectedVersion,
    awaitActiveVersionLoad,
  } = options;

  async function selectParticipant(participant: SubjectSummary) {
    const nodeText = participantNodeRef(participant);
    if (!nodeText) return;
    await router.push(
      locations.studyLocation({
        stage: "conduct",
        section: "participants",
        status: state.statusFilter.value,
        site: state.siteFilter.value,
        q: state.participantSearchFilter.value,
        node: nodeText,
      })
    );
    await canvas.requestInspectorFocus({
      nodeRef: nodeText,
      scrollIntoView: true,
    });
  }

  async function selectVersion(
    version: KernelProtocolVersion,
    verb?: InspectorVerbRequest
  ) {
    if (!version.ref) return;
    const sameNode = state.selectedVersionText.value === version.ref;
    await router.push(
      locations.scopedStudyLocation({
        stage: "design",
        section: "protocol-versions",
        version: version.ref,
        node: version.ref,
      })
    );
    if (sameNode) {
      setDirectInspectedVersion(version);
    } else {
      await nextTick();
      await awaitActiveVersionLoad();
    }
    await nextTick();
    await canvas.requestInspectorFocus({
      nodeRef: version.ref,
      verb: verb ?? null,
      scrollIntoView: true,
    });
  }

  function onSoaContextChange(snapshot: SoaContextSnapshot) {
    soaSnapshot.value = snapshot;
  }

  function onSoaFocusCell(payload: {
    visitId: string | null;
    specId: string | null;
  }) {
    focusedSoaCell.value = payload;
    inspectorRef.value?.expand();
  }

  function buildSoaRouteQuery(
    payload: SoaSelectionPayload,
    nextVersion: string,
    validNode: string | undefined
  ) {
    return locations.scopedStudyLocation({
      stage: "design",
      section: "schedule-of-activities",
      version: nextVersion || undefined,
      node: validNode,
      visit: payload.visitId || undefined,
      spec: payload.specId || undefined,
    });
  }

  async function selectSoa(payload: SoaSelectionPayload) {
    const nextVersion = payload.versionRef || state.versionScopeText.value;
    const parsedNext = payload.nodeRef ? parseNodeRef(payload.nodeRef) : null;
    const validNode = parsedNext ? payload.nodeRef : undefined;
    if (!nextVersion && !validNode) return;
    focusedSoaCell.value = null;
    await router.push(buildSoaRouteQuery(payload, nextVersion, validNode));
    await nextTick();
    if (parsedNext?.kind === "protocol_version") await awaitActiveVersionLoad();
    await nextTick();
    await canvas.requestInspectorFocus({
      nodeRef: validNode || nextVersion || null,
      scrollIntoView: true,
    });
  }

  function shouldDropParticipantNode(
    currentNode: string,
    siteId: string,
    siteChanged: boolean
  ): boolean {
    const parsedNode = parseNodeRef(currentNode);
    const isParticipantNode =
      parsedNode?.kind === "enrollment" || parsedNode?.kind === "participant";
    if (siteChanged && isParticipantNode) return true;
    return (
      Boolean(siteId && state.selectedParticipant.value) &&
      !participantMatchesActiveSite(state.selectedParticipant.value, siteId)
    );
  }

  function applyParticipantFilter(filter: {
    status: string;
    siteId: string;
    q?: string;
  }) {
    const nextSearch = (filter.q ?? "").trim();
    const siteChanged = filter.siteId !== state.siteFilter.value;
    const currentNode = single(route.query.node);
    const shouldDropNode = shouldDropParticipantNode(
      currentNode,
      filter.siteId,
      siteChanged
    );
    if (
      siteChanged &&
      canvas.record.subjectCode &&
      !isSubjectCompatibleWithSite(
        state.studyCode.value,
        filter.siteId,
        canvas.record.subjectCode
      )
    ) {
      canvas.clearActiveRecord();
    }
    syncWorkspaceScope({
      studyId: state.studyCode.value,
      siteId: filter.siteId,
    });
    const location = locations.studyLocation({
      stage: "conduct",
      section: "participants",
      status: filter.status,
      site: filter.siteId,
      q: nextSearch,
      node: shouldDropNode ? undefined : currentNode,
    });
    const onlySearchChanged =
      filter.status === state.statusFilter.value &&
      !siteChanged &&
      nextSearch !== state.participantSearchFilter.value;
    if (onlySearchChanged || siteChanged) router.replace(location);
    else router.push(location);
  }

  function applyStudyQueryFilter(filter: StudyQueriesFilterState) {
    router.replace(
      locations.studyLocation({
        stage: "data",
        section: "queries",
        status: filter.status,
        owner: filter.owner,
        origin: filter.origin,
        priority: filter.priority,
        escalated: filter.escalated,
        assignee: filter.assignee,
        site: filter.site,
        subject: filter.participant,
        changed: filter.changed,
      })
    );
  }

  function drillToParticipants(status: string) {
    router.push(
      locations.scopedStudyLocation({
        stage: "conduct",
        section: "participants",
        status,
      })
    );
  }

  function openParticipantsForSite(siteCode: string) {
    router.push(
      locations.studyLocation({
        stage: "conduct",
        section: "participants",
        site: siteCode,
      })
    );
  }

  async function goToPaletteTarget(target: PaletteTarget) {
    paletteOpen.value = false;
    if (target.participant && !target.studyCode) {
      canvas.rememberParticipants([target.participant]);
    }
    const triggerEl =
      typeof document !== "undefined"
        ? ((document.getElementById(
            "btn-open-palette"
          ) as HTMLElement | null) ??
          (document.activeElement instanceof HTMLElement &&
          document.activeElement !== document.body
            ? document.activeElement
            : null))
        : null;
    await executePaletteTarget(target, {
      router,
      currentRouteName: route.name,
      currentQuery: route.query,
      activeStudyCode: state.studyCode.value,
      triggerEl,
      workspaceScope: {
        studyCode: state.studyCode.value,
        siteId: state.siteFilter.value || state.zoomSite.value,
        explicitSiteId: state.siteFilter.value,
        recordParticipantParam: single(route.query.participant).trim(),
        inspectorNodeParam: single(route.query.node).trim(),
        versionParam: state.versionScopeText.value || undefined,
      },
      onFocusInspector: async (nodeRef) => {
        if (target.participant) {
          canvas.rememberParticipants([target.participant]);
        }
        await canvas.requestInspectorFocus({
          nodeRef: nodeRef ?? null,
          scrollIntoView: true,
        });
      },
    });
  }

  return {
    selectParticipant,
    selectVersion,
    onSoaContextChange,
    onSoaFocusCell,
    selectSoa,
    applyParticipantFilter,
    applyStudyQueryFilter,
    drillToParticipants,
    openParticipantsForSite,
    goToPaletteTarget,
  };
}
