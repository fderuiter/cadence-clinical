/** Intent and exact revision come from the server-issued signing context. */
export interface SignatureIntent {
  readonly recordId: string;
  readonly signerId: string;
  readonly recordLabel: string;
  readonly revision: string;
  readonly meaning: string;
  readonly signerName: string;
}

export interface SignatureReceipt {
  readonly signedAt: string;
  readonly intent: SignatureIntent;
}

export type SignatureState =
  | { readonly status: "idle" }
  | {
      readonly status: "challenging";
      readonly attempt: number;
      readonly intent: SignatureIntent;
    }
  | {
      readonly status: "signing";
      readonly attempt: number;
      readonly intent: SignatureIntent;
    }
  | { readonly status: "attested"; readonly receipt: SignatureReceipt }
  | { readonly status: "rejected"; readonly message: string }
  | { readonly status: "expired" };

type SignatureResult =
  | { readonly type: "attested"; readonly receipt: SignatureReceipt }
  | { readonly type: "rejected"; readonly message: string }
  | { readonly type: "expired" };

export type SignatureEvent =
  | {
      readonly type: "begin";
      readonly attempt: number;
      readonly intent: SignatureIntent;
    }
  | { readonly type: "reset" }
  | ({ readonly attempt: number } & (
      { readonly type: "verified" } | SignatureResult
    ));

function matchesIntent(
  expected: SignatureIntent,
  recorded: SignatureIntent
): boolean {
  return (
    expected.recordId === recorded.recordId &&
    expected.signerId === recorded.signerId &&
    expected.revision === recorded.revision &&
    expected.meaning === recorded.meaning
  );
}

/** Accept verification and receipts only from the server. Never store step-up credentials in state. */
export function transitionSignature(
  state: SignatureState,
  event: SignatureEvent
): SignatureState {
  if (event.type === "reset") return { status: "idle" };
  if (event.type === "begin") {
    if (state.status !== "idle") return state;
    return {
      status: "challenging",
      attempt: event.attempt,
      intent: event.intent,
    };
  }
  if (state.status !== "challenging" && state.status !== "signing")
    return state;
  if (state.attempt !== event.attempt) return state;
  return resolveAttempt(state, event);
}

function resolveAttempt(
  state: Extract<SignatureState, { status: "challenging" | "signing" }>,
  event: { readonly type: "verified" } | SignatureResult
): SignatureState {
  switch (event.type) {
    case "verified":
      return { ...state, status: "signing" };
    case "attested":
      if (state.status !== "signing") return state;
      return matchesIntent(state.intent, event.receipt.intent)
        ? { status: "attested", receipt: event.receipt }
        : {
            status: "rejected",
            message:
              "The signature confirmation did not match the record under review.",
          };
    case "rejected":
      return { status: "rejected", message: event.message };
    case "expired":
      return { status: "expired" };
  }
}
