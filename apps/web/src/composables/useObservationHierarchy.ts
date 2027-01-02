import { computed, ref, watch, type Ref } from "vue";
import {
  kernelApi,
  type KernelObservation,
  type KernelObservationRevision,
} from "../api/kernelApi";
import { formatObservationValue } from "../api/observationValue";
import { normalizeLookupNodeRef } from "../canvas/nodeResolver";

export interface ObservationGroupMemberRow {
  ref: string;
  concept: string;
  conceptNodeRef: string | null;
  isGroup: boolean;
  formattedValue: string;
  observedAt: string;
  observedTimeZone?: string | null;
  observedOffsetMinutes?: number | null;
  version: number | string;
  depth: number;
}

export function useObservationHierarchy(options: {
  observation: Ref<KernelObservation | null>;
  observationRevisions: Ref<KernelObservation["revisions"]>;
  cleanObservationRef: Ref<string>;
}) {
  const { observation, observationRevisions, cleanObservationRef } = options;

  const selectedAnchorRevision = ref<number | null>(null);
  const anchoredRevisions = ref<KernelObservationRevision[] | null>(null);
  const historyLoading = ref(false);
  const historyError = ref<string | null>(null);

  const groupMembers = ref<ObservationGroupMemberRow[]>([]);
  const groupMembersLoading = ref(false);
  const groupMembersError = ref<string | null>(null);

  const availableAnchorRevisions = computed(() =>
    observationRevisions.value
      .map((r) => Number(r.number))
      .filter((n) => Number.isFinite(n) && n >= 1)
  );

  const activeAsOfRevision = computed<number | null>(() => {
    if (selectedAnchorRevision.value !== null) {
      return selectedAnchorRevision.value;
    }
    const serverAnchor = observation.value?.as_of_revision;
    return typeof serverAnchor === "number" ? serverAnchor : null;
  });

  const displayedRevisions = computed(
    () => anchoredRevisions.value ?? observationRevisions.value
  );

  function resetAnchorRevision() {
    selectedAnchorRevision.value = null;
    anchoredRevisions.value = null;
    historyError.value = null;
  }

  async function selectAnchorRevision(rev: number | null) {
    if (rev === null || !Number.isFinite(rev) || rev < 1) {
      resetAnchorRevision();
      return;
    }
    selectedAnchorRevision.value = rev;
    historyLoading.value = true;
    historyError.value = null;
    try {
      const history = await kernelApi.getObservationHistory(
        `${cleanObservationRef.value}@${rev}`
      );
      anchoredRevisions.value = history.revisions;
    } catch (error) {
      anchoredRevisions.value = null;
      historyError.value =
        error instanceof Error ? error.message : String(error);
    } finally {
      historyLoading.value = false;
    }
  }

  async function loadGroupMembers(obs: KernelObservation | null) {
    if (!obs?.is_group) {
      groupMembers.value = [];
      groupMembersError.value = null;
      return;
    }
    groupMembersLoading.value = true;
    groupMembersError.value = null;
    try {
      const result = await kernelApi.getObservationGroupMembers(
        cleanObservationRef.value
      );
      groupMembers.value = result.members.map((member) => ({
        ref: member.ref,
        concept: member.concept,
        conceptNodeRef: normalizeLookupNodeRef(member.concept),
        isGroup: Boolean(member.is_group),
        formattedValue: member.is_group
          ? "Group container"
          : formatObservationValue(member.value),
        observedAt: member.observed_at,
        observedTimeZone: member.observed_time_zone,
        observedOffsetMinutes:
          member.observed_offset_minutes !== null &&
          member.observed_offset_minutes !== undefined
            ? Number(member.observed_offset_minutes)
            : null,
        version: member.version,
        depth: Number(member.depth ?? 1),
      }));
    } catch (error) {
      groupMembers.value = [];
      groupMembersError.value =
        error instanceof Error ? error.message : String(error);
    } finally {
      groupMembersLoading.value = false;
    }
  }

  watch(
    () => [observation.value?.ref, observation.value?.is_group],
    () => {
      void loadGroupMembers(observation.value);
    }
  );

  return {
    selectedAnchorRevision,
    availableAnchorRevisions,
    activeAsOfRevision,
    displayedRevisions,
    historyLoading,
    historyError,
    selectAnchorRevision,
    resetAnchorRevision,
    groupMembers,
    groupMembersLoading,
    groupMembersError,
  };
}
