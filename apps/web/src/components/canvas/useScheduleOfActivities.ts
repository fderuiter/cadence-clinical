import { computed, ref, watch } from "vue";
import { getActivePinia } from "pinia";
import {
  describeKernelError,
  isMasked,
  kernelApi,
  type KernelProtocolVersion,
  type KernelScheduleOfActivities,
  type KernelSoaColumn,
  type KernelSoaRow,
} from "../../api/kernelApi";
import { parseNodeRef } from "../../canvas/nodeRef";
import {
  ensureNodesResolved,
  getNodeDisplay,
  normalizeLookupNodeRef,
  seedNodeSummary,
} from "../../canvas/nodeResolver";
import { pickDefaultProtocolVersionRef } from "../../canvas/protocolVersionDefaults";
import { openEntityPeekDrawer } from "../../composables/useEntityPeekDrawer";
import { useKernelStudyRef } from "../../composables/useKernelStudyRef";
import { useStudyCanvasStore } from "../../stores/studyCanvas";
import {
  formatSoaRowFrequency,
  formatSoaVisitTiming,
  protocolVersionRefsMatch,
  resolveSoaApplicableFootnotes,
  type SoaContextSnapshot,
  type SoaSelectionPayload,
} from "./soaInspectorContext";

export interface UseScheduleOfActivitiesProps {
  readonly studyCode: string;
  readonly versionRef?: string;
  readonly selectedRef?: string;
}

export function useScheduleOfActivities(
  props: UseScheduleOfActivitiesProps,
  callbacks: {
    onSelect: (payload: SoaSelectionPayload) => void;
    onContextChange?: (snapshot: SoaContextSnapshot) => void;
  }
) {
  const versions = ref<KernelProtocolVersion[]>([]);
  const localVersionRef = ref("");
  const rawSoa = ref<KernelScheduleOfActivities | null>(null);
  const soaVersionRef = ref("");
  const soaLoading = ref(false);
  const soaError = ref("");
  let soaRequest = 0;

  const visibleVersions = computed(() =>
    versions.value.filter((v) => Boolean(v.ref) && !isMasked(v))
  );

  const byVersionId = computed(
    () =>
      new Map(
        visibleVersions.value.flatMap((v) => {
          const parsed = parseNodeRef(v.ref);
          return parsed ? [[parsed.id, v] as const] : [];
        })
      )
  );

  const propVersionRef = computed(() => {
    const explicit = props.versionRef || "";
    if (explicit && parseNodeRef(explicit)?.kind === "protocol_version") {
      return explicit;
    }
    const legacy = props.selectedRef || "";
    if (legacy && parseNodeRef(legacy)?.kind === "protocol_version") {
      return legacy;
    }
    return "";
  });

  const activeVersionRef = computed(() => {
    if (propVersionRef.value) return propVersionRef.value;
    if (localVersionRef.value) return localVersionRef.value;
    return pickDefaultProtocolVersionRef(versions.value);
  });

  const activeVersion = computed<KernelProtocolVersion | null>(() => {
    const target = activeVersionRef.value;
    if (!target) return null;
    const targetId = parseNodeRef(target)?.id;
    return (
      visibleVersions.value.find(
        (v) =>
          v.ref === target || (targetId && parseNodeRef(v.ref)?.id === targetId)
      ) ?? null
    );
  });

  const resolvedActiveVersionRef = computed(
    () => activeVersion.value?.ref ?? activeVersionRef.value
  );

  const parentVersion = computed<KernelProtocolVersion | null>(() => {
    const parentRef = activeVersion.value?.parent_version;
    if (!parentRef) return null;
    const parentId = parseNodeRef(parentRef)?.id;
    return parentId ? (byVersionId.value.get(parentId) ?? null) : null;
  });

  const parentVersionNodeRef = computed(
    () =>
      parentVersion.value?.ref ??
      (parseNodeRef(activeVersion.value?.parent_version)
        ? activeVersion.value!.parent_version!
        : "")
  );

  const parentVersionLabel = computed(() =>
    parentVersion.value ? `Version ${parentVersion.value.number}` : ""
  );

  watch(
    propVersionRef,
    (next, prev) => {
      if (next) {
        localVersionRef.value = next;
      } else if (prev) {
        localVersionRef.value = pickDefaultProtocolVersionRef(versions.value);
      }
    },
    { immediate: true }
  );

  const {
    studyLoading: loading,
    studyError: error,
    noStudy,
  } = useKernelStudyRef(() => props.studyCode, {
    onReset: () => {
      soaRequest += 1;
      versions.value = [];
      localVersionRef.value = "";
      rawSoa.value = null;
      soaVersionRef.value = "";
      soaLoading.value = false;
      soaError.value = "";
    },
    onResolved: async (study, { isCurrent }) => {
      const listed = await kernelApi.listProtocolVersions(study);
      if (!isCurrent()) return;
      versions.value = listed;
      for (const v of listed) {
        if (v.ref && !isMasked(v)) {
          seedNodeSummary(v.ref, {
            kind: "protocol_version",
            title: `Version ${v.number}`,
            status: v.status,
          });
        }
      }
      if (!localVersionRef.value) {
        localVersionRef.value = pickDefaultProtocolVersionRef(listed);
      }
    },
  });

  function seedScheduleNodeSummaries(matrix: KernelScheduleOfActivities) {
    const toResolve: string[] = [];
    for (const epoch of matrix.epochs ?? []) {
      if (epoch.protocol_element && parseNodeRef(epoch.protocol_element)) {
        seedNodeSummary(epoch.protocol_element, {
          kind: "protocol_element",
          title: epoch.name,
          code: epoch.epoch_id,
        });
      }
    }
    for (const col of matrix.columns ?? []) {
      if (col.protocol_element && parseNodeRef(col.protocol_element)) {
        seedNodeSummary(col.protocol_element, {
          kind: "protocol_element",
          title: col.name,
          code: col.activity_id,
        });
      }
    }
    for (const row of matrix.rows ?? []) {
      if (row.protocol_element && parseNodeRef(row.protocol_element)) {
        seedNodeSummary(row.protocol_element, {
          kind: "protocol_element",
          title: row.name,
          code: row.collection_spec_id,
        });
      }
      if (
        row.form_version_snapshot &&
        parseNodeRef(row.form_version_snapshot)
      ) {
        seedNodeSummary(row.form_version_snapshot, {
          kind: "form_version_snapshot",
          title: `${row.name} form`,
          code: row.collection_spec_id,
        });
      }
      for (const concept of row.concepts ?? []) {
        const normalized = normalizeLookupNodeRef(concept);
        if (normalized) {
          toResolve.push(normalized);
        }
      }
    }
    if (toResolve.length) {
      ensureNodesResolved(toResolve);
    }
  }

  function isMatrixPairedWithVersion(
    matrix: KernelScheduleOfActivities | null,
    targetRef: string,
    fetchedRef: string
  ): boolean {
    if (!matrix || !targetRef) return false;
    if (
      matrix.version &&
      !protocolVersionRefsMatch(matrix.version, targetRef)
    ) {
      return false;
    }
    return fetchedRef
      ? protocolVersionRefsMatch(fetchedRef, targetRef)
      : Boolean(matrix.version);
  }

  const soa = computed<KernelScheduleOfActivities | null>(() =>
    isMatrixPairedWithVersion(
      rawSoa.value,
      resolvedActiveVersionRef.value,
      soaVersionRef.value
    )
      ? rawSoa.value
      : null
  );

  async function loadSchedule(versionRef: string) {
    if (
      !versionRef ||
      typeof kernelApi.getScheduleOfActivities !== "function"
    ) {
      soaRequest += 1;
      rawSoa.value = null;
      soaVersionRef.value = "";
      soaLoading.value = false;
      return;
    }
    if (
      !isMatrixPairedWithVersion(rawSoa.value, versionRef, soaVersionRef.value)
    ) {
      rawSoa.value = null;
      soaVersionRef.value = "";
    }
    const req = ++soaRequest;
    soaLoading.value = true;
    soaError.value = "";
    try {
      const loaded = await kernelApi.getScheduleOfActivities(versionRef);
      if (req !== soaRequest) return;
      rawSoa.value = loaded;
      soaVersionRef.value =
        loaded.version && protocolVersionRefsMatch(loaded.version, versionRef)
          ? loaded.version
          : versionRef;
      seedScheduleNodeSummaries(loaded);
    } catch (err) {
      if (req === soaRequest) {
        rawSoa.value = null;
        soaVersionRef.value = "";
        soaError.value = describeKernelError(err);
      }
    } finally {
      if (req === soaRequest) {
        soaLoading.value = false;
      }
    }
  }

  watch(
    [() => props.studyCode, resolvedActiveVersionRef],
    ([code, versionRef]) => {
      const pinia = getActivePinia();
      if (pinia && code) {
        useStudyCanvasStore(pinia).setActiveDesignVersion(
          code,
          versionRef || null
        );
      }
      if (versionRef) {
        void loadSchedule(versionRef);
      } else {
        soaRequest += 1;
        rawSoa.value = null;
        soaVersionRef.value = "";
        soaLoading.value = false;
      }
    },
    { immediate: true }
  );

  watch(
    () =>
      [resolvedActiveVersionRef.value, activeVersion.value, soa.value] as const,
    ([verRef, ver, matrix]) => {
      callbacks.onContextChange?.({
        versionRef: verRef,
        version: ver,
        soa: matrix,
      });
    },
    { immediate: true }
  );

  const epochSpans = computed(() => {
    const matrix = soa.value;
    if (!matrix || !matrix.columns.length) return [];
    const epochsById = new Map(
      (matrix.epochs ?? []).map((ep) => [ep.epoch_id, ep])
    );
    const groups: Array<{
      key: string;
      name: string;
      span: number;
      protocolElement?: string | null;
    }> = [];
    for (const col of matrix.columns) {
      const ep = epochsById.get(col.epoch_id);
      const name = ep?.name || col.epoch_id;
      const prev = groups[groups.length - 1];
      if (prev && prev.key === col.epoch_id) {
        prev.span += 1;
      } else {
        groups.push({
          key: col.epoch_id,
          name,
          span: 1,
          protocolElement: ep?.protocol_element ?? null,
        });
      }
    }
    return groups;
  });

  function isScheduled(row: KernelSoaRow, colIdx: number): boolean {
    return (row.columns ?? []).some((idx) => Number(idx) === colIdx);
  }

  function cellAriaLabel(
    row: KernelSoaRow,
    col: KernelSoaColumn,
    scheduled: boolean
  ): string {
    return `${row.name} at ${col.name}: ${scheduled ? "Scheduled" : "Not scheduled"}. Inspect lineage`;
  }

  function resolveGovernedOrVersionRef(
    ...candidates: Array<string | null | undefined>
  ): string {
    for (const candidate of candidates) {
      if (candidate && parseNodeRef(candidate)) return candidate;
    }
    return resolvedActiveVersionRef.value;
  }

  function onVersionChange(event: Event) {
    const next = (event.target as HTMLSelectElement).value;
    if (!next) return;
    localVersionRef.value = next;
    callbacks.onSelect({
      versionRef: next,
      nodeRef: next,
      visitId: null,
      specId: null,
    });
  }

  function onColumnClick(col: KernelSoaColumn) {
    const target = resolveGovernedOrVersionRef(col.protocol_element);
    if (!target) return;
    callbacks.onSelect({
      versionRef: resolvedActiveVersionRef.value,
      nodeRef: target,
      visitId: col.activity_id,
      specId: null,
    });
  }

  function onRowClick(row: KernelSoaRow) {
    const target = resolveGovernedOrVersionRef(row.protocol_element);
    if (!target) return;
    callbacks.onSelect({
      versionRef: resolvedActiveVersionRef.value,
      nodeRef: target,
      visitId: null,
      specId: row.collection_spec_id,
    });
  }

  function onCellClick(row: KernelSoaRow, col: KernelSoaColumn) {
    const target = resolveGovernedOrVersionRef(
      row.protocol_element,
      col.protocol_element
    );
    if (!target) return;
    callbacks.onSelect({
      versionRef: resolvedActiveVersionRef.value,
      nodeRef: target,
      visitId: col.activity_id,
      specId: row.collection_spec_id,
    });
  }

  function inspectParentVersion() {
    if (!parentVersionNodeRef.value) return;
    callbacks.onSelect({
      versionRef: resolvedActiveVersionRef.value,
      nodeRef: parentVersionNodeRef.value,
      visitId: null,
      specId: null,
    });
  }

  function openParentVersionPeek() {
    if (!parentVersionNodeRef.value) return;
    inspectParentVersion();
    openEntityPeekDrawer({
      nodeRef: parentVersionNodeRef.value,
      label: parentVersionLabel.value || "Parent protocol version",
    });
  }

  function rowElementRef(raw?: string | null): string | null {
    return raw && parseNodeRef(raw) ? raw : null;
  }

  const parentDisplayText = computed(() =>
    parentVersionNodeRef.value
      ? getNodeDisplay(parentVersionNodeRef.value, parentVersionLabel.value)
          .label
      : parentVersionLabel.value
  );

  const parentPeekLabel = computed(() => {
    const m = /^Version\s+(\d+)/i.exec(parentVersionLabel.value);
    return m ? `Peek v${m[1]}.0` : "Peek";
  });

  const statusLine = computed(() => {
    if (loading.value || soaLoading.value) {
      return "Loading schedule of activities…";
    }
    if (noStudy.value) {
      return `Study ${props.studyCode} wasn't found or isn't visible to your account.`;
    }
    if (!visibleVersions.value.length) {
      return `${props.studyCode} has no protocol versions yet.`;
    }
    if (!soa.value) {
      return "Select a protocol version to view its schedule of activities.";
    }
    const visitCount = soa.value.columns.length;
    const formCount = soa.value.rows.length;
    const epochCount = soa.value.epochs.length;
    return `${epochCount} ${epochCount === 1 ? "epoch" : "epochs"}, ${visitCount} ${visitCount === 1 ? "visit" : "visits"}, ${formCount} ${formCount === 1 ? "collection spec" : "collection specs"}.`;
  });

  return {
    loading,
    error,
    noStudy,
    soaLoading,
    soaError,
    soa,
    visibleVersions,
    activeVersionRef: resolvedActiveVersionRef,
    activeVersion,
    parentVersionNodeRef,
    parentVersionLabel,
    parentDisplayText,
    parentPeekLabel,
    epochSpans,
    statusLine,
    helpers: {
      isScheduled,
      rowElementRef,
      formatVisitTiming: formatSoaVisitTiming,
      formatRowFrequency: formatSoaRowFrequency,
      footnotesForCell: (row: KernelSoaRow, col: KernelSoaColumn) =>
        resolveSoaApplicableFootnotes(soa.value, row, col),
      cellAriaLabel,
      onVersionChange,
      onColumnClick,
      onRowClick,
      onCellClick,
      inspectParentVersion,
      openParentVersionPeek,
    },
  };
}
