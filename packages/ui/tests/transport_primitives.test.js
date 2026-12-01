import { describe, expect, it } from "vitest";
import {
  CHANGE_REASON_HEADER,
  IDEMPOTENCY_KEY_HEADER,
  MINIMUM_CHANGE_REASON_LENGTH,
  SIG_TOKEN_HEADER,
  buildAuditHeaders,
  buildMutationHeaders,
  buildSignedMutationHeaders,
  encodeChangeReason,
  ensureEncodedChangeReasonHeader,
  extractProblemDetail,
  extractProblemErrorCode,
  extractProblemFieldErrors,
  parseContentDispositionFilename,
} from "../index.js";

describe("packages/ui shared transport primitives", () => {
  it("encodes non-ASCII and control-character change reasons once per RFC 8187", () => {
    expect(MINIMUM_CHANGE_REASON_LENGTH).toBe(10);
    expect(encodeChangeReason("")).toBe("");
    expect(encodeChangeReason("Routine SDV review")).toBe("Routine SDV review");
    const encoded = encodeChangeReason("IRB — 承認");
    expect(encoded).toBe("UTF-8''IRB%20%E2%80%94%20%E6%89%BF%E8%AA%8D");
    expect(ensureEncodedChangeReasonHeader(encoded)).toBe(encoded);
    expect(ensureEncodedChangeReasonHeader("IRB — 承認")).toBe(encoded);
    expect(encodeChangeReason("utf-8''literal")).toBe(
      "UTF-8''utf-8%27%27literal"
    );
  });

  it("builds Part 11 audit, mutation, and signed mutation headers", () => {
    expect(
      buildAuditHeaders({
        changeReason: "Amend — v2",
        sigToken: "sig-tok-1",
      })
    ).toEqual({
      [CHANGE_REASON_HEADER]: "UTF-8''Amend%20%E2%80%94%20v2",
      [SIG_TOKEN_HEADER]: "sig-tok-1",
    });

    expect(buildMutationHeaders("Lock visit", "idem-1")).toEqual({
      [CHANGE_REASON_HEADER]: "Lock visit",
      [IDEMPOTENCY_KEY_HEADER]: "idem-1",
    });

    expect(
      buildSignedMutationHeaders("Sign CRF — PI", "idem-2", "sig-99")
    ).toEqual({
      [CHANGE_REASON_HEADER]: "UTF-8''Sign%20CRF%20%E2%80%94%20PI",
      [IDEMPOTENCY_KEY_HEADER]: "idem-2",
      [SIG_TOKEN_HEADER]: "sig-99",
    });
  });

  it("extracts ProblemDetails error codes, field errors, and detail messages", () => {
    const apiErr = {
      status: 422,
      data: {
        title: "Validation failed",
        detail: "Entry rejected",
        extensions: { code: "ECRF_INVALID_FIELD" },
        errors: { systolic_bp: ["Must be >= 50"] },
      },
    };
    expect(extractProblemErrorCode(apiErr)).toBe("ECRF_INVALID_FIELD");
    expect(extractProblemErrorCode(null)).toBeNull();
    expect(extractProblemFieldErrors(apiErr)).toEqual({
      systolic_bp: ["Must be >= 50"],
    });
    expect(extractProblemDetail(apiErr)).toBe("Entry rejected");

    const fastApiErr = {
      detail: [{ loc: ["body", "visit_date"], msg: "Date required" }],
    };
    expect(extractProblemFieldErrors(fastApiErr)).toEqual({
      visit_date: ["Date required"],
    });
    expect(extractProblemDetail(fastApiErr)).toBe(
      "body.visit_date: Date required"
    );
  });

  it("parses Content-Disposition filenames including UTF-8 ext-values", () => {
    expect(
      parseContentDispositionFilename(
        "attachment; filename*=UTF-8''protocol%20v2.pdf",
        "fallback.pdf"
      )
    ).toBe("protocol v2.pdf");
    expect(
      parseContentDispositionFilename(
        'inline; filename="audit-pack.zip"',
        "fallback.zip"
      )
    ).toBe("audit-pack.zip");
    expect(parseContentDispositionFilename(null, "default.bin")).toBe(
      "default.bin"
    );
  });
});
