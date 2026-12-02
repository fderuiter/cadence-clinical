import { queryOptions } from "@tanstack/vue-query";

import {
  getVisitNotesFixture,
  saveVisitNotesFixture,
} from "../api/visit-notes-fixture";
import { validateVisitNotes } from "../domain/visit-notes";

export const visitNotesQuery = queryOptions({
  queryKey: ["reference", "visit-notes"],
  queryFn: getVisitNotesFixture,
  retry: false,
});

export { saveVisitNotesFixture as saveVisitNotes, validateVisitNotes };
