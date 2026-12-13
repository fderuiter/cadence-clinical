import { computed, type Ref } from "vue";
import type { KernelObservation } from "../api/kernelApi";

export const OBSERVATION_REVISION_COLUMNS = [
  {
    key: "number",
    label: "Revision",
    sticky: "left" as const,
    cardRole: "identifier" as const,
    mono: true,
  },
  { key: "value", label: "Value", mono: true },
  { key: "reason_for_change", label: "Reason" },
  { key: "recorded_by", label: "Recorded by" },
  { key: "recorded_at", label: "Recorded", mono: true },
  { key: "recorded_until", label: "Superseded", mono: true },
];

export const OBSERVATION_AUDIT_COLUMNS = [
  {
    key: "sequence",
    label: "Sequence",
    sticky: "left" as const,
    cardRole: "identifier" as const,
    mono: true,
  },
  { key: "recorded_at", label: "When", mono: true },
  { key: "actor_id", label: "Who" },
  { key: "action", label: "Action" },
  { key: "version", label: "Version", mono: true },
  { key: "reason_for_change", label: "Reason" },
];

function parseOptionalOffsetMinutes(
  raw: number | string | null | undefined
): number | null {
  if (raw === null || raw === undefined || raw === "") return null;
  const num = Number(raw);
  return Number.isFinite(num) ? num : null;
}

export function useObservationTemporal(
  observation: Ref<KernelObservation | null>,
  observationRevisions: Ref<KernelObservation["revisions"]>
) {
  const observationObservedTimeZone = computed<string | null>(() => {
    const obs = observation.value as
      (KernelObservation & { observed_time_zone?: string | null }) | null;
    return obs?.observed_time_zone ?? null;
  });

  const observationObservedOffsetMinutes = computed<number | null>(() => {
    const obs = observation.value as
      | (KernelObservation & {
          observed_offset_minutes?: number | string | null;
        })
      | null;
    return parseOptionalOffsetMinutes(obs?.observed_offset_minutes);
  });

  const latestRevision = computed(() =>
    observationRevisions.value.length > 0
      ? observationRevisions.value[observationRevisions.value.length - 1]
      : null
  );

  const latestRevisionTimeZone = computed<string | null>(() => {
    const rev = latestRevision.value as {
      recorded_at_time_zone?: string | null;
    } | null;
    return rev?.recorded_at_time_zone ?? null;
  });

  const latestRevisionOffsetMinutes = computed<number | null>(() => {
    const rev = latestRevision.value as {
      recorded_at_offset_minutes?: number | string | null;
    } | null;
    return parseOptionalOffsetMinutes(rev?.recorded_at_offset_minutes);
  });

  return {
    observationObservedTimeZone,
    observationObservedOffsetMinutes,
    latestRevision,
    latestRevisionTimeZone,
    latestRevisionOffsetMinutes,
  };
}
