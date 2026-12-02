import type { RouteLocationRaw } from "vue-router";
import type {
  KernelProtocolDraftSummary,
  KernelProtocolFormSummary,
  KernelProtocolVersion,
  KernelScheduleOfActivities,
  KernelSoaColumn,
  KernelSoaRow,
} from "../../api/kernelApi";
import { parseNodeRef } from "../../canvas/nodeRef";
import { normalizeLookupNodeRef } from "../../canvas/nodeResolver";

export interface SoaSelectionPayload {
  versionRef: string;
  nodeRef: string;
  visitId?: string | null;
  specId?: string | null;
}

export interface SoaContextSnapshot {
  versionRef: string;
  version: KernelProtocolVersion | null;
  soa: KernelScheduleOfActivities | null;
}

export interface SoaResolvedFootnote {
  number: number;
  kind: string | null;
  text: string;
}

export interface SoaInspectorContext {
  kind: "cell" | "visit" | "spec";
  headerKind: string;
  headerTitle: string;
  version: KernelProtocolVersion | null;
  versionRef: string;
  epochName: string | null;
  column: KernelSoaColumn | null;
  row: KernelSoaRow | null;
  scheduled: boolean;
  unscheduledLog: boolean;
  statusLabel: string;
  visitWindowLabel: string | null;
  locations: string[];
  footnotes: SoaResolvedFootnote[];
  governanceStatusLabel: string;
  isUngoverned: boolean;
  protocolElementRef: string | null;
  formElementRef: string | null;
  visitElementRef: string | null;
  activeTarget: "form" | "visit";
  formSnapshotRef: string | null;
  concepts: string[];
  itemCount: number;
  frequencyLabel: string | null;
  repeating: boolean;
  draftFormSummary: KernelProtocolFormSummary | null;
  draftSummary: KernelProtocolDraftSummary | null;
  participantLabel: string | null;
  newFormLocation: RouteLocationRaw | null;
}

export function protocolVersionRefsMatch(
  left: string | null | undefined,
  right: string | null | undefined
): boolean {
  const cleanLeft = (left ?? "").trim();
  const cleanRight = (right ?? "").trim();
  if (!cleanLeft || !cleanRight) return false;
  if (cleanLeft === cleanRight) return true;
  const parsedLeft = parseNodeRef(cleanLeft);
  const parsedRight = parseNodeRef(cleanRight);
  if (
    !parsedLeft ||
    !parsedRight ||
    parsedLeft.kind !== "protocol_version" ||
    parsedRight.kind !== "protocol_version" ||
    parsedLeft.id !== parsedRight.id
  ) {
    return false;
  }
  if (parsedLeft.version !== undefined && parsedRight.version !== undefined) {
    return parsedLeft.version === parsedRight.version;
  }
  return true;
}

export function sameProtocolElementId(
  left: string | null | undefined,
  right: string | null | undefined
): boolean {
  const cleanLeft = (left ?? "").trim();
  const cleanRight = (right ?? "").trim();
  if (!cleanLeft || !cleanRight) return false;
  if (cleanLeft === cleanRight) return true;
  const parsedLeft = parseNodeRef(cleanLeft);
  const parsedRight = parseNodeRef(cleanRight);
  return Boolean(
    parsedLeft &&
    parsedRight &&
    parsedLeft.kind === "protocol_element" &&
    parsedRight.kind === "protocol_element" &&
    parsedLeft.id === parsedRight.id
  );
}

export function formatSoaVisitTiming(col: KernelSoaColumn): string {
  if (col.study_day === null || col.study_day === undefined) {
    return "Event-driven";
  }
  const wb = Number(col.window_before ?? 0);
  const wa = Number(col.window_after ?? 0);
  const win = wb || wa ? ` (-${wb}/+${wa}d)` : "";
  return `Day ${col.study_day}${win}`;
}

export function formatSoaRowFrequency(row: KernelSoaRow): string {
  const freq = Number(row.frequency ?? row.columns?.length ?? 0);
  if (freq === 0) return "Unscheduled / log";
  return `${freq} ${freq === 1 ? "visit" : "visits"}`;
}

export function resolveSoaApplicableFootnotes(
  soa: KernelScheduleOfActivities | null | undefined,
  row?: KernelSoaRow | null,
  col?: KernelSoaColumn | null
): SoaResolvedFootnote[] {
  if (!soa?.footnotes?.length) return [];
  const wantedNumbers = new Set<number>(
    [...(col?.footnotes ?? []), ...(row?.footnotes ?? [])]
      .map((n) => Number(n))
      .filter((n) => Number.isFinite(n))
  );
  const targetIds = new Set<string>(
    [col?.activity_id, row?.collection_spec_id].filter((v): v is string =>
      Boolean(v)
    )
  );
  return soa.footnotes
    .filter((fn) => {
      const fnNum = Number(fn.number);
      if (Number.isFinite(fnNum) && wantedNumbers.has(fnNum)) return true;
      const appliesTo = (fn as { applies_to?: readonly string[] }).applies_to;
      if (appliesTo?.some((id: string) => targetIds.has(id))) return true;
      return false;
    })
    .map((fn) => ({
      number: Number(fn.number),
      kind: fn.kind ?? null,
      text: fn.text,
    }));
}

export function buildSoaInspectorContext(options: {
  soa: KernelScheduleOfActivities | null | undefined;
  snapshotVersionRef?: string | null;
  version: KernelProtocolVersion | null | undefined;
  fallbackVersion?: KernelProtocolVersion | null;
  versionRef: string;
  inspectedNodeRef?: string | null;
  visitId?: string | null;
  specId?: string | null;
  draftSummary?: KernelProtocolDraftSummary | null;
  participantLabel?: string | null;
  newFormCellLocationFor?: (
    specId: string,
    visitId?: string | null
  ) => RouteLocationRaw | null;
}): SoaInspectorContext | null {
  const { soa, versionRef } = options;
  const cleanVisit = (options.visitId ?? "").trim();
  const cleanSpec = (options.specId ?? "").trim();
  if (!soa || (!cleanVisit && !cleanSpec)) return null;
  if (
    options.snapshotVersionRef &&
    versionRef &&
    !protocolVersionRefsMatch(options.snapshotVersionRef, versionRef)
  ) {
    return null;
  }
  if (
    soa.version &&
    versionRef &&
    !protocolVersionRefsMatch(soa.version, versionRef)
  ) {
    return null;
  }
  const version =
    options.version &&
    (!versionRef || protocolVersionRefsMatch(options.version.ref, versionRef))
      ? options.version
      : options.fallbackVersion &&
          (!versionRef ||
            protocolVersionRefsMatch(options.fallbackVersion.ref, versionRef))
        ? options.fallbackVersion
        : null;
  if (
    soa.version &&
    version?.ref &&
    !protocolVersionRefsMatch(soa.version, version.ref)
  ) {
    return null;
  }

  const colIdx = cleanVisit
    ? soa.columns.findIndex((c) => c.activity_id === cleanVisit)
    : -1;
  const column = colIdx >= 0 ? soa.columns[colIdx] : null;
  const row = cleanSpec
    ? (soa.rows.find((r) => r.collection_spec_id === cleanSpec) ?? null)
    : null;

  if (!column && !row) return null;

  const kind: "cell" | "visit" | "spec" =
    column && row ? "cell" : column ? "visit" : "spec";

  const epochName = column
    ? (soa.epochs.find((e) => e.epoch_id === column.epoch_id)?.name ??
      column.epoch_id)
    : null;

  const unscheduledLog = Boolean(
    row && (!row.columns || row.columns.length === 0)
  );
  const scheduled =
    column && row
      ? (row.columns ?? []).some((idx) => Number(idx) === colIdx)
      : !unscheduledLog;

  const statusLabel =
    kind === "cell"
      ? scheduled
        ? "Scheduled"
        : "Not scheduled"
      : kind === "spec"
        ? unscheduledLog
          ? "Unscheduled / log"
          : "Planned collection"
        : column?.repeating
          ? "Repeating visit"
          : "Planned visit";

  const versionSuffix = version
    ? ` · Version ${version.number} (${version.status})`
    : "";
  const baseKindLabel =
    kind === "cell"
      ? scheduled
        ? "Scheduled cell"
        : "Unscheduled cell"
      : kind === "visit"
        ? "Planned visit"
        : "Collection spec";

  const headerKind = `${baseKindLabel}${versionSuffix}`;
  const headerTitle =
    column && row
      ? `${row.name} at ${column.name}`
      : column
        ? column.name
        : row!.name;

  const rawFormElementRef = row?.protocol_element ?? "";
  const formElementRef =
    rawFormElementRef && parseNodeRef(rawFormElementRef)
      ? rawFormElementRef
      : null;
  const rawVisitElementRef = column?.protocol_element ?? "";
  const visitElementRef =
    rawVisitElementRef && parseNodeRef(rawVisitElementRef)
      ? rawVisitElementRef
      : null;

  const activeTarget: "form" | "visit" =
    kind === "visit"
      ? "visit"
      : kind === "spec"
        ? "form"
        : visitElementRef &&
            sameProtocolElementId(options.inspectedNodeRef, visitElementRef) &&
            !sameProtocolElementId(options.inspectedNodeRef, formElementRef)
          ? "visit"
          : formElementRef
            ? "form"
            : visitElementRef
              ? "visit"
              : "form";

  const protocolElementRef =
    activeTarget === "visit"
      ? (visitElementRef ?? formElementRef)
      : (formElementRef ?? visitElementRef);
  const rawFormSnap = row?.form_version_snapshot ?? "";
  const formSnapshotRef =
    rawFormSnap && parseNodeRef(rawFormSnap) ? rawFormSnap : null;

  const isApproved =
    String(version?.status ?? "").toLowerCase() === "approved" &&
    Boolean(protocolElementRef);
  const governanceStatusLabel = isApproved
    ? "Governed"
    : version?.status
      ? `${version.status} (ungoverned preview)`
      : "Draft (ungoverned preview)";

  const concepts = (row?.concepts ?? []).map(
    (c) => normalizeLookupNodeRef(c) ?? c
  );
  const draftSummary =
    options.draftSummary &&
    (!options.draftSummary.version?.ref ||
      !versionRef ||
      protocolVersionRefsMatch(options.draftSummary.version.ref, versionRef))
      ? options.draftSummary
      : null;
  const draftFormSummary =
    row && draftSummary?.forms?.length
      ? (draftSummary.forms.find(
          (f) =>
            f.id.toLowerCase() === row.collection_spec_id.toLowerCase() ||
            f.name.toLowerCase() === row.name.toLowerCase()
        ) ?? null)
      : null;

  const itemCount =
    row?.item_ids?.length ?? draftFormSummary?.items?.length ?? 0;

  const canStartForm = Boolean(
    row &&
    options.newFormCellLocationFor &&
    (kind === "spec" || scheduled || unscheduledLog)
  );
  const newFormLocation =
    canStartForm && row && options.newFormCellLocationFor
      ? options.newFormCellLocationFor(
          row.collection_spec_id,
          column ? column.activity_id : null
        )
      : null;

  return {
    kind,
    headerKind,
    headerTitle,
    version: version ?? null,
    versionRef,
    epochName,
    column,
    row,
    scheduled,
    unscheduledLog,
    statusLabel,
    visitWindowLabel: column ? formatSoaVisitTiming(column) : null,
    locations: column?.locations ? [...column.locations] : [],
    footnotes: resolveSoaApplicableFootnotes(soa, row, column),
    governanceStatusLabel,
    isUngoverned: !isApproved,
    protocolElementRef,
    formElementRef,
    visitElementRef,
    activeTarget,
    formSnapshotRef,
    concepts,
    itemCount,
    frequencyLabel: row ? formatSoaRowFrequency(row) : null,
    repeating: Boolean(row?.repeating ?? column?.repeating),
    draftFormSummary,
    draftSummary,
    participantLabel: options.participantLabel ?? null,
    newFormLocation,
  };
}
