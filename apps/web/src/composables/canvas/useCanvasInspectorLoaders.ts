import { computed, ref, watch, type Ref } from "vue";
import type { SubjectSummary } from "../../api/executionApi";
import {
  kernelApi,
  type KernelNode,
  type KernelProtocolDraftSummary,
  type KernelProtocolVersion,
} from "../../api/kernelApi";
import { formatNodeRef } from "../../canvas/nodeRef";
import {
  canResolveNodesRemotely,
  ensureNodesResolved,
  getNodeDisplay,
  resolveNode,
  seedNodeSummary,
} from "../../canvas/nodeResolver";
import {
  buildSoaInspectorContext,
  type SoaContextSnapshot,
} from "../../components/canvas/soaInspectorContext";
import type { CanvasLocationBuilders } from "./useCanvasNavigation";
import type { CanvasRouteState } from "./useCanvasRouteState";
import type { CanvasInspectorHandle } from "./useCanvasViewportLayout";

export interface UseCanvasInspectorLoadersOptions {
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  soaSnapshot: Ref<SoaContextSnapshot>;
  focusedSoaCell: Ref<{ visitId: string | null; specId: string | null } | null>;
}

export function useCanvasInspectorLoaders(
  options: UseCanvasInspectorLoadersOptions
) {
  const { state, locations, inspectorRef, soaSnapshot, focusedSoaCell } =
    options;

  const soaDraftSummary = ref<KernelProtocolDraftSummary | null>(null);
  let soaDraftSummaryReq = 0;

  watch(
    [
      state.studyCode,
      () => state.section.value?.id,
      state.versionScopeText,
      state.initialVisitId,
      state.initialSpecId,
    ],
    ([nextStudy, nextSection], [prevStudy]) => {
      focusedSoaCell.value = null;
      if (nextStudy !== prevStudy || nextSection !== "schedule-of-activities") {
        soaSnapshot.value = { versionRef: "", version: null, soa: null };
      }
    }
  );

  watch(
    [() => state.section.value?.id, () => soaSnapshot.value.versionRef],
    async ([secId, verRef]) => {
      const req = ++soaDraftSummaryReq;
      soaDraftSummary.value = null;
      if (
        secId !== "schedule-of-activities" ||
        !verRef ||
        typeof kernelApi.getProtocolDesignSummary !== "function"
      ) {
        return;
      }
      try {
        const summary = await kernelApi.getProtocolDesignSummary(verRef);
        if (req === soaDraftSummaryReq) soaDraftSummary.value = summary;
      } catch {
        // Optional draft summary when protocol content exists.
      }
    },
    { immediate: true }
  );

  const effectiveSoaVisitId = computed(() =>
    focusedSoaCell.value
      ? (focusedSoaCell.value.visitId ?? "")
      : state.initialVisitId.value
  );
  const effectiveSoaSpecId = computed(() =>
    focusedSoaCell.value
      ? (focusedSoaCell.value.specId ?? "")
      : state.initialSpecId.value
  );

  const soaActiveParticipant = computed<SubjectSummary | null>(() => {
    if (state.activeFormParticipant.value) {
      return state.activeFormParticipant.value;
    }
    return state.hasRecordScope.value && state.zoomParticipant.value
      ? state.zoomParticipant.value
      : null;
  });

  const hasSoaParticipantScope = computed(() =>
    Boolean(
      soaActiveParticipant.value || state.activeParticipantScopeParam.value
    )
  );

  watch(
    [() => state.section.value?.id, state.recordRef],
    ([secId, refNode]) => {
      if (
        secId === "schedule-of-activities" &&
        refNode &&
        !state.activeFormParticipant.value &&
        canResolveNodesRemotely()
      ) {
        ensureNodesResolved([formatNodeRef(refNode)]);
      }
    },
    { immediate: true }
  );

  const soaParticipantLabel = computed<string | null>(() => {
    if (soaActiveParticipant.value?.subject_id) {
      return soaActiveParticipant.value.subject_id;
    }
    if (state.participantCodeQuery.value)
      return state.participantCodeQuery.value;
    return state.recordRef.value
      ? getNodeDisplay(formatNodeRef(state.recordRef.value)).label
      : null;
  });

  function soaNewFormCellLocationFor(specId: string, visitId?: string | null) {
    if (soaActiveParticipant.value) {
      return locations.newFormCellLocationFor(
        soaActiveParticipant.value,
        specId,
        visitId
      );
    }
    if (!state.activeParticipantScopeParam.value) return null;
    return locations.studyLocation({
      stage: "conduct",
      participant: state.activeParticipantScopeParam.value,
      form: "new",
      spec: specId || undefined,
      visit: visitId || undefined,
    });
  }

  const inspectedVersion = ref<KernelProtocolVersion | null>(null);
  const inspectedVersionError = ref("");
  let versionRequest = 0;
  let activeVersionLoadPromise: Promise<void> = Promise.resolve();

  async function loadInspectedProtocolVersion(text: string) {
    const request = ++versionRequest;
    inspectedVersion.value = null;
    inspectedVersionError.value = "";
    if (!text) return;
    try {
      const version = await kernelApi.getProtocolVersion(text);
      if (request !== versionRequest) return;
      inspectedVersion.value = version;
      const versionNumber =
        version.number !== null && version.number !== undefined
          ? String(version.number)
          : text;
      if (version.ref) {
        seedNodeSummary(version.ref, {
          kind: "protocol_version",
          code: versionNumber,
          title: `Protocol v${versionNumber}`,
          status: version.status,
        });
      }
    } catch (e) {
      if (request === versionRequest) {
        inspectedVersionError.value =
          e instanceof Error ? e.message : String(e);
      }
    }
  }

  function setDirectInspectedVersion(version: KernelProtocolVersion) {
    versionRequest += 1;
    inspectedVersion.value = version;
    inspectedVersionError.value = "";
  }

  function retryProtocolVersionLoad() {
    return state.selectedVersionText.value
      ? loadInspectedProtocolVersion(state.selectedVersionText.value)
      : undefined;
  }

  watch(
    state.selectedVersionText,
    (text) => {
      activeVersionLoadPromise = loadInspectedProtocolVersion(text);
    },
    { immediate: true }
  );

  const inspectedGenericNode = ref<KernelNode | null>(null);
  const inspectedGenericLoading = ref(false);
  let genericNodeRequest = 0;

  watch(state.inspectedNodeText, (next, prev) => {
    if (next && next !== prev) inspectorRef.value?.expand();
  });

  watch(
    state.selectedGenericNodeRef,
    async (text) => {
      const request = ++genericNodeRequest;
      inspectedGenericNode.value = null;
      inspectedGenericLoading.value = false;
      if (!text) return;
      inspectedGenericLoading.value = true;
      const resolved = await resolveNode(text);
      if (request !== genericNodeRequest) return;
      inspectedGenericLoading.value = false;
      inspectedGenericNode.value = resolved;
    },
    { immediate: true }
  );

  const isSelectedParticipantMissing = computed(
    () =>
      Boolean(state.selectedNode.value) &&
      !state.selectedParticipant.value &&
      !state.isSelectedParticipantLoading.value &&
      !inspectedGenericLoading.value &&
      !inspectedGenericNode.value
  );

  const soaInspectorContext = computed(() => {
    if (state.section.value?.id !== "schedule-of-activities") return null;
    return buildSoaInspectorContext({
      soa: soaSnapshot.value.soa,
      snapshotVersionRef: soaSnapshot.value.versionRef,
      version: soaSnapshot.value.version,
      fallbackVersion: inspectedVersion.value,
      versionRef:
        state.versionScopeText.value ||
        soaSnapshot.value.versionRef ||
        state.selectedVersionText.value,
      visitId: effectiveSoaVisitId.value,
      specId: effectiveSoaSpecId.value,
      draftSummary: soaDraftSummary.value,
      participantLabel: soaParticipantLabel.value,
      newFormCellLocationFor: hasSoaParticipantScope.value
        ? soaNewFormCellLocationFor
        : undefined,
    });
  });

  function clearSoaDraftSummary() {
    soaDraftSummary.value = null;
  }

  return {
    effectiveSoaVisitId,
    effectiveSoaSpecId,
    hasSoaParticipantScope,
    soaParticipantLabel,
    soaNewFormCellLocationFor,
    soaInspectorContext,
    inspectedVersion,
    inspectedVersionError,
    inspectedGenericNode,
    inspectedGenericLoading,
    isSelectedParticipantMissing,
    setDirectInspectedVersion,
    retryProtocolVersionLoad,
    clearSoaDraftSummary,
    awaitActiveVersionLoad: () => activeVersionLoadPromise,
  };
}
