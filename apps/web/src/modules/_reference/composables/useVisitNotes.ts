import { QueryClient } from "@tanstack/vue-query";
import { computed, onMounted, onScopeDispose, shallowRef } from "vue";
import { transitionEcrf } from "ui/workflows";
import type { EcrfEvent, EcrfState } from "ui/workflows";

import {
  saveVisitNotes,
  validateVisitNotes,
  visitNotesQuery,
} from "../application/visit-notes";
import type { VisitNotes } from "../domain/visit-notes";

export function useVisitNotes() {
  // A local client isolates this synthetic reference from live workspace queries.
  const cache = new QueryClient();
  const state = shallowRef<EcrfState<VisitNotes>>({
    status: "loading",
    request: 0,
  });
  let sequence = 0;
  let disposed = false;
  onScopeDispose(() => {
    disposed = true;
    cache.clear();
  });

  function dispatch(event: EcrfEvent<VisitNotes>) {
    if (!disposed) state.value = transitionEcrf(state.value, event);
  }

  async function load() {
    const request = ++sequence;
    dispatch({ type: "reload", request });
    try {
      const snapshot = await cache.fetchQuery(visitNotesQuery);
      dispatch({ type: "loaded", request, snapshot });
    } catch {
      dispatch({
        type: "load-failed",
        request,
        message: "Try loading the visit again.",
      });
    }
  }

  function edit(notes: string) {
    dispatch({ type: "edit", draft: { notes } });
  }

  async function save() {
    const operation = ++sequence;
    dispatch({ type: "validate", operation });
    const current = state.value;
    if (current.status !== "validating" || current.operation !== operation)
      return;

    const errors = validateVisitNotes(current.draft);
    if (Object.keys(errors).length) {
      dispatch({ type: "invalid", operation, errors });
      return;
    }

    dispatch({ type: "validated", operation });
    try {
      const snapshot = await saveVisitNotes(
        current.draft,
        current.base.revision
      );
      if (!disposed) cache.setQueryData(visitNotesQuery.queryKey, snapshot);
      dispatch({ type: "saved", operation, snapshot });
    } catch {
      dispatch({
        type: "save-failed",
        operation,
        message: "Your changes are still available to retry.",
      });
    }
  }

  onMounted(load);

  return { state: computed(() => state.value), edit, save };
}
