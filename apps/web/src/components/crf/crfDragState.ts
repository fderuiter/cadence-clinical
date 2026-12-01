import { ref } from "vue";
import type { DesignerField, DesignerSection } from "../../stores/designer.js";

export const CRF_DRAG_MIME = "application/x-cadence-crf-drag";

export type CrfDragPayload =
  | {
      kind: "section";
      sectionId: string;
      sectionIndex: number;
    }
  | {
      kind: "field";
      sourceSectionId: string;
      fieldId: string;
      fieldIndex: number;
    };

export const activeCrfDrag = ref<CrfDragPayload | null>(null);

export function isEventFromHandle(
  event: Event | null | undefined,
  handleSelector: string
): boolean {
  if (!event) return false;
  const rawTarget = event.target as
    (Node & { closest?: (selector: string) => Element | null }) | null;
  if (!rawTarget) return false;
  const element =
    typeof rawTarget.closest === "function"
      ? rawTarget
      : rawTarget.parentElement;
  return Boolean(
    element &&
    typeof element.closest === "function" &&
    element.closest(handleSelector)
  );
}

export function writeCrfDragPayload(
  event: DragEvent | null | undefined,
  payload: CrfDragPayload
): void {
  activeCrfDrag.value = payload;
  const dt = event?.dataTransfer;
  if (!dt) return;
  try {
    dt.effectAllowed = "move";
    const serialized = JSON.stringify(payload);
    dt.setData(CRF_DRAG_MIME, serialized);
    dt.setData("text/plain", serialized);
  } catch {
    // Ignore read-only synthetic DataTransfer implementations in tests
  }
}

export function readCrfDragPayload(
  event?: DragEvent | null
): CrfDragPayload | null {
  if (activeCrfDrag.value) {
    return activeCrfDrag.value;
  }
  const dt = event?.dataTransfer;
  if (!dt || typeof dt.getData !== "function") {
    return null;
  }
  try {
    const raw = dt.getData(CRF_DRAG_MIME) || dt.getData("text/plain");
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<CrfDragPayload>;
    if (
      parsed &&
      parsed.kind === "section" &&
      typeof parsed.sectionId === "string" &&
      typeof parsed.sectionIndex === "number"
    ) {
      return parsed as CrfDragPayload;
    }
    if (
      parsed &&
      parsed.kind === "field" &&
      typeof parsed.sourceSectionId === "string" &&
      typeof parsed.fieldId === "string" &&
      typeof parsed.fieldIndex === "number"
    ) {
      return parsed as CrfDragPayload;
    }
  } catch {
    return null;
  }
  return null;
}

export function clearCrfDragPayload(): void {
  activeCrfDrag.value = null;
}

export function moveFieldAcrossSections(
  sections: DesignerSection[],
  sourceSectionId: string,
  fieldId: string,
  targetSectionId: string,
  targetIndex?: number
): DesignerSection[] | null {
  const sourceSectionIdx = sections.findIndex((s) => s.id === sourceSectionId);
  const targetSectionIdx = sections.findIndex((s) => s.id === targetSectionId);
  if (sourceSectionIdx === -1 || targetSectionIdx === -1) {
    return null;
  }

  const sourceItems = [...(sections[sourceSectionIdx].items || [])];
  const fieldIdx = sourceItems.findIndex((f) => f.id === fieldId);
  if (fieldIdx === -1) {
    return null;
  }

  const [movedField] = sourceItems.splice(fieldIdx, 1) as [DesignerField];

  if (sourceSectionIdx === targetSectionIdx) {
    const insertAt =
      typeof targetIndex === "number"
        ? Math.max(0, Math.min(targetIndex, sourceItems.length))
        : sourceItems.length;
    if (insertAt === fieldIdx) {
      return null;
    }
    sourceItems.splice(insertAt, 0, movedField);
    const updated = [...sections];
    updated[sourceSectionIdx] = {
      ...sections[sourceSectionIdx],
      items: sourceItems,
    };
    return updated;
  }

  const targetItems = [...(sections[targetSectionIdx].items || [])];
  const insertAt =
    typeof targetIndex === "number"
      ? Math.max(0, Math.min(targetIndex, targetItems.length))
      : targetItems.length;
  targetItems.splice(insertAt, 0, movedField);

  const updated = [...sections];
  updated[sourceSectionIdx] = {
    ...sections[sourceSectionIdx],
    items: sourceItems,
  };
  updated[targetSectionIdx] = {
    ...sections[targetSectionIdx],
    items: targetItems,
  };
  return updated;
}
