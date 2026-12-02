import type { FormRevision, FormSnapshot } from "ui/workflows";

import type { VisitNotes } from "../domain/visit-notes";

/** Synthetic adapter used only for the unregistered reference page. */
export async function getVisitNotesFixture(): Promise<
  FormSnapshot<VisitNotes>
> {
  return {
    values: { notes: "" },
    revision: { version: "1", recordedAt: "2026-12-01T12:00:00Z" },
  };
}

export async function saveVisitNotesFixture(
  values: VisitNotes,
  expectedRevision: FormRevision
): Promise<FormSnapshot<VisitNotes>> {
  return {
    values,
    revision: {
      version: String(Number(expectedRevision.version) + 1),
      recordedAt: "2026-12-01T12:01:00Z",
    },
  };
}
