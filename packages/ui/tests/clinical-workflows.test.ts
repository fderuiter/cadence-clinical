import { describe, expect, it } from "vitest";

import { transitionEcrf, transitionSignature } from "../src/workflows";
import type {
  EcrfState,
  FormSnapshot,
  SignatureIntent,
  SignatureReceipt,
} from "../src/workflows";

type Draft = { readonly note: string };
const base: FormSnapshot<Draft> = {
  values: { note: "First measurement" },
  revision: { version: "1", recordedAt: "2026-12-01T12:00:00Z" },
};
const current: FormSnapshot<Draft> = {
  ...base,
  revision: { ...base.revision, version: "2" },
};
const draft: Draft = { note: "Corrected measurement" };
const loading: EcrfState<Draft> = { status: "loading", request: 1 };
const editing = transitionEcrf(loading, {
  type: "loaded",
  request: 1,
  snapshot: base,
});
const changed = transitionEcrf(editing, { type: "edit", draft });
const validating = transitionEcrf(changed, { type: "validate", operation: 2 });
const saving = transitionEcrf(validating, { type: "validated", operation: 2 });

describe("eCRF editing", () => {
  it("matches load and save acknowledgements to their requests and trusts the server revision", () => {
    expect(
      transitionEcrf(loading, { type: "loaded", request: 0, snapshot: base })
    ).toBe(loading);
    expect(editing).toMatchObject({ status: "editing", base, dirty: false });
    expect(validating).toMatchObject({ status: "validating", draft, base });
    expect(saving).toMatchObject({ status: "saving", draft, base });
    expect(
      transitionEcrf(saving, { type: "saved", operation: 1, snapshot: current })
    ).toBe(saving);
    expect(
      transitionEcrf(saving, { type: "saved", operation: 2, snapshot: current })
    ).toEqual({
      status: "saved",
      snapshot: current,
    });
  });

  it("loads again after a failed initial request", () => {
    const failed = transitionEcrf(loading, {
      type: "load-failed",
      request: 1,
      message: "Try again.",
    });
    expect(failed).toEqual({ status: "load-failed", message: "Try again." });
    expect(transitionEcrf(failed, { type: "reload", request: 2 })).toEqual({
      status: "loading",
      request: 2,
    });
  });

  it("guards pristine drafts and ignores edits and validation results for an in-flight save", () => {
    expect(transitionEcrf(editing, { type: "validate", operation: 3 })).toBe(
      editing
    );
    expect(
      transitionEcrf(saving, { type: "edit", draft: { note: "Other" } })
    ).toBe(saving);
    expect(
      transitionEcrf(validating, { type: "validated", operation: 1 })
    ).toBe(validating);
    expect(
      transitionEcrf(validating, {
        type: "saved",
        operation: 2,
        snapshot: current,
      })
    ).toBe(validating);
  });

  it("keeps the draft and shows the validation errors", () => {
    const errors = { note: "Enter a visit note." };
    expect(
      transitionEcrf(validating, { type: "invalid", operation: 2, errors })
    ).toEqual({
      status: "editing",
      draft,
      base,
      dirty: true,
      errors,
    });
  });

  it("requires an explicit discard before reloading unsaved changes and guards writes in flight", () => {
    expect(transitionEcrf(changed, { type: "reload", request: 3 })).toBe(
      changed
    );
    expect(
      transitionEcrf(changed, {
        type: "reload",
        request: 3,
        discardDraft: true,
      })
    ).toEqual({
      status: "loading",
      request: 3,
    });
    expect(
      transitionEcrf(saving, { type: "reload", request: 3, discardDraft: true })
    ).toBe(saving);
  });

  it("keeps the failed draft available for retry with its original revision", () => {
    const failed = transitionEcrf(saving, {
      type: "save-failed",
      operation: 2,
      message: "Try again.",
    });
    expect(failed).toEqual({
      status: "failed",
      draft,
      base,
      message: "Try again.",
    });
    expect(
      transitionEcrf(failed, { type: "validate", operation: 3 })
    ).toMatchObject({
      status: "validating",
      draft,
      base,
      operation: 3,
    });
  });

  it("requires explicit conflict resolution before attempting a save against the latest revision", () => {
    const conflict = transitionEcrf(saving, {
      type: "conflict",
      operation: 2,
      current,
    });
    expect(conflict).toEqual({ status: "conflict", draft, base, current });
    expect(transitionEcrf(conflict, { type: "validate", operation: 3 })).toBe(
      conflict
    );
    expect(transitionEcrf(conflict, { type: "resolve", draft })).toMatchObject({
      status: "editing",
      draft,
      base: current,
      dirty: true,
    });
    expect(transitionEcrf(conflict, { type: "use-current" })).toMatchObject({
      status: "editing",
      draft: current.values,
      base: current,
      dirty: false,
    });
  });

  it("tracks uncertain write status separately from failure and supports reconciliation or safe retry", () => {
    const uncertain = transitionEcrf(saving, {
      type: "save-uncertain",
      operation: 2,
      message: "Connection dropped before server confirmation",
      attemptedAt: "14:22",
      timezone: "America/New_York",
    });
    expect(uncertain).toEqual({
      status: "uncertain",
      draft,
      base,
      message: "Connection dropped before server confirmation",
      attemptedAt: "14:22",
      timezone: "America/New_York",
    });
    expect(transitionEcrf(uncertain, { type: "reload", request: 3 })).toBe(
      uncertain
    );
    expect(
      transitionEcrf(uncertain, { type: "reconciled", snapshot: current })
    ).toEqual({
      status: "saved",
      snapshot: current,
    });
    expect(
      transitionEcrf(uncertain, { type: "validate", operation: 4 })
    ).toMatchObject({
      status: "validating",
      draft,
      base,
      operation: 4,
    });
  });
});

const intent: SignatureIntent = {
  recordId: "record-binding",
  signerId: "signer-binding",
  recordLabel: "Visit Notes",
  revision: "3",
  meaning: "Authorship",
  signerName: "Riley Chen",
};
const receipt: SignatureReceipt = { intent, signedAt: "2026-12-01T12:02:00Z" };
const challenging = transitionSignature(
  { status: "idle" },
  { type: "begin", attempt: 1, intent }
);
const signing = transitionSignature(challenging, {
  type: "verified",
  attempt: 1,
});

describe("electronic signature", () => {
  it("accepts a receipt only after the matching identity challenge succeeds", () => {
    expect(
      transitionSignature(challenging, {
        type: "attested",
        attempt: 1,
        receipt,
      })
    ).toBe(challenging);
    expect(
      transitionSignature(challenging, { type: "verified", attempt: 2 })
    ).toBe(challenging);
    expect(signing).toEqual({ status: "signing", attempt: 1, intent });
    expect(
      transitionSignature(signing, { type: "attested", attempt: 1, receipt })
    ).toEqual({
      status: "attested",
      receipt,
    });
  });

  it.each(["recordId", "signerId", "revision", "meaning"] as const)(
    "rejects receipt mismatch in %s even when display labels match",
    (field) => {
      expect(
        transitionSignature(signing, {
          type: "attested",
          attempt: 1,
          receipt: { ...receipt, intent: { ...intent, [field]: "different" } },
        })
      ).toMatchObject({ status: "rejected" });
    }
  );

  it("keeps challenge rejection and expiration distinct and rejects stale completions after reset", () => {
    expect(
      transitionSignature(challenging, { type: "expired", attempt: 1 })
    ).toEqual({ status: "expired" });
    expect(
      transitionSignature(signing, {
        type: "rejected",
        attempt: 1,
        message: "Signing was denied.",
      })
    ).toEqual({
      status: "rejected",
      message: "Signing was denied.",
    });
    const idle = transitionSignature(signing, { type: "reset" });
    expect(
      transitionSignature(idle, { type: "attested", attempt: 1, receipt })
    ).toEqual({ status: "idle" });
  });
});
