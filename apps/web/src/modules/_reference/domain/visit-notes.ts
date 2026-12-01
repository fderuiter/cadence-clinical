import type { FormErrors } from "ui/workflows";

export interface VisitNotes {
  readonly notes: string;
}

export const notesLimit = 200;

export function validateVisitNotes(draft: VisitNotes): FormErrors {
  if (!draft.notes.trim()) return { notes: "Enter a visit note." };
  if (draft.notes.length > notesLimit)
    return { notes: `Use ${notesLimit} characters or fewer.` };
  return {};
}
