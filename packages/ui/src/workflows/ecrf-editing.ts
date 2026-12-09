export interface FormRevision {
  readonly version: string;
  readonly recordedAt: string;
}

export interface FormSnapshot<Draft> {
  readonly values: Draft;
  readonly revision: FormRevision;
}

interface FormSession<Draft> {
  readonly draft: Draft;
  readonly base: FormSnapshot<Draft>;
}

export type FormErrors = Readonly<Record<string, string>>;

export type EcrfState<Draft> =
  | { readonly status: "loading"; readonly request: number }
  | { readonly status: "load-failed"; readonly message: string }
  | (FormSession<Draft> & {
      readonly status: "editing";
      readonly dirty: boolean;
      readonly errors: FormErrors;
    })
  | (FormSession<Draft> & {
      readonly status: "validating" | "saving";
      readonly operation: number;
    })
  | (FormSession<Draft> & {
      readonly status: "failed";
      readonly message: string;
    })
  | (FormSession<Draft> & {
      readonly status: "uncertain";
      readonly message: string;
      readonly attemptedAt?: string;
      readonly timezone?: string;
    })
  | (FormSession<Draft> & {
      readonly status: "conflict";
      readonly current: FormSnapshot<Draft>;
    })
  | { readonly status: "saved"; readonly snapshot: FormSnapshot<Draft> };

type ValidationEvent =
  | { readonly type: "validated"; readonly operation: number }
  | {
      readonly type: "invalid";
      readonly operation: number;
      readonly errors: FormErrors;
    };

type SaveResult<Draft> =
  | { readonly type: "saved"; readonly snapshot: FormSnapshot<Draft> }
  | { readonly type: "save-failed"; readonly message: string }
  | {
      readonly type: "save-uncertain";
      readonly message: string;
      readonly attemptedAt?: string;
      readonly timezone?: string;
    }
  | { readonly type: "conflict"; readonly current: FormSnapshot<Draft> };

type ReconcileEvent<Draft> =
  | { readonly type: "reconciled"; readonly snapshot: FormSnapshot<Draft> }
  | { readonly type: "reconcile-failed"; readonly message: string };

export type EcrfEvent<Draft> =
  | {
      readonly type: "reload";
      readonly request: number;
      readonly discardDraft?: boolean;
    }
  | {
      readonly type: "loaded";
      readonly request: number;
      readonly snapshot: FormSnapshot<Draft>;
    }
  | {
      readonly type: "load-failed";
      readonly request: number;
      readonly message: string;
    }
  | { readonly type: "edit"; readonly draft: Draft }
  | { readonly type: "validate"; readonly operation: number }
  | ValidationEvent
  | (SaveResult<Draft> & { readonly operation: number })
  | ReconcileEvent<Draft>
  | { readonly type: "resolve"; readonly draft: Draft }
  | { readonly type: "use-current" };

function editing<Draft>(
  draft: Draft,
  base: FormSnapshot<Draft>,
  dirty: boolean,
  errors: FormErrors = {}
): EcrfState<Draft> {
  return { status: "editing", draft, base, dirty, errors };
}

function loadTransition<Draft>(
  state: EcrfState<Draft>,
  event: EcrfEvent<Draft>
): EcrfState<Draft> {
  if (event.type === "reload") {
    return canReload(state, event.discardDraft)
      ? { status: "loading", request: event.request }
      : state;
  }
  if (
    state.status !== "loading" ||
    !("request" in event) ||
    event.request !== state.request
  )
    return state;
  if (event.type === "loaded")
    return editing(event.snapshot.values, event.snapshot, false);
  return { status: "load-failed", message: event.message };
}

function canReload<Draft>(
  state: EcrfState<Draft>,
  discardDraft = false
): boolean {
  switch (state.status) {
    case "validating":
    case "saving":
      return false;
    case "editing":
      return !state.dirty || discardDraft;
    case "failed":
    case "uncertain":
    case "conflict":
      return discardDraft;
    default:
      return true;
  }
}

function editTransition<Draft>(
  state: EcrfState<Draft>,
  draft: Draft
): EcrfState<Draft> {
  switch (state.status) {
    case "saved":
      return editing(draft, state.snapshot, true);
    case "editing":
    case "failed":
    case "uncertain":
      return editing(draft, state.base, true);
    default:
      return state;
  }
}

function validationTransition<Draft>(
  state: EcrfState<Draft>,
  event: ValidationEvent
): EcrfState<Draft> {
  if (state.status !== "validating" || state.operation !== event.operation)
    return state;
  if (event.type === "invalid")
    return editing(state.draft, state.base, true, event.errors);
  return { ...state, status: "saving" };
}

function saveTransition<Draft>(
  state: EcrfState<Draft>,
  event: SaveResult<Draft> & { readonly operation: number }
): EcrfState<Draft> {
  if (state.status !== "saving" || state.operation !== event.operation)
    return state;
  const { draft, base } = state;
  switch (event.type) {
    case "saved":
      return { status: "saved", snapshot: event.snapshot };
    case "save-failed":
      return { status: "failed", draft, base, message: event.message };
    case "save-uncertain":
      return {
        status: "uncertain",
        draft,
        base,
        message: event.message,
        ...(event.attemptedAt ? { attemptedAt: event.attemptedAt } : {}),
        ...(event.timezone ? { timezone: event.timezone } : {}),
      };
    case "conflict":
      return { status: "conflict", draft, base, current: event.current };
  }
}

function reconcileTransition<Draft>(
  state: EcrfState<Draft>,
  event: ReconcileEvent<Draft>
): EcrfState<Draft> {
  if (state.status !== "uncertain") return state;
  if (event.type === "reconciled") {
    return { status: "saved", snapshot: event.snapshot };
  }
  return {
    status: "failed",
    draft: state.draft,
    base: state.base,
    message: event.message,
  };
}

function saveOrReconcileTransition<Draft>(
  state: EcrfState<Draft>,
  event: Extract<
    EcrfEvent<Draft>,
    {
      type:
        | "saved"
        | "save-failed"
        | "save-uncertain"
        | "conflict"
        | "reconciled"
        | "reconcile-failed";
    }
  >
): EcrfState<Draft> {
  if (event.type === "reconciled" || event.type === "reconcile-failed") {
    return reconcileTransition(state, event);
  }
  return saveTransition(state, event);
}

/** Keep operation numbers unique within the session and pass server-issued revisions through unchanged. */
export function transitionEcrf<Draft>(
  state: EcrfState<Draft>,
  event: EcrfEvent<Draft>
): EcrfState<Draft> {
  if (
    event.type === "reload" ||
    event.type === "loaded" ||
    event.type === "load-failed"
  ) {
    return loadTransition(state, event);
  }
  if (event.type === "edit") return editTransition(state, event.draft);
  if (event.type === "validate") return startValidation(state, event.operation);
  if (event.type === "validated" || event.type === "invalid") {
    return validationTransition(state, event);
  }
  if (event.type === "resolve" || event.type === "use-current") {
    return resolveConflict(state, event);
  }
  return saveOrReconcileTransition(state, event);
}

function startValidation<Draft>(
  state: EcrfState<Draft>,
  operation: number
): EcrfState<Draft> {
  if (
    state.status !== "failed" &&
    state.status !== "uncertain" &&
    !(state.status === "editing" && state.dirty)
  )
    return state;
  return {
    status: "validating",
    draft: state.draft,
    base: state.base,
    operation,
  };
}

function resolveConflict<Draft>(
  state: EcrfState<Draft>,
  event:
    | { readonly type: "resolve"; readonly draft: Draft }
    | { readonly type: "use-current" }
): EcrfState<Draft> {
  if (state.status !== "conflict") return state;
  return event.type === "resolve"
    ? editing(event.draft, state.current, true)
    : editing(state.current.values, state.current, false);
}
