import { describe, it, expect } from "vitest";
import {
  REDACTED_MARKER,
  containsSensitiveDiagnosticData,
  formatRedactedDiagnosticError,
  redactDiagnosticText,
} from "@/utils/diagnosticRedaction";

const SYNTHETIC_JWT = [
  "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9",
  "eyJzdWIiOiJzdWJqLTk5OSJ9",
  "syntheticSignaturePart1234",
].join(".");
const SYNTHETIC_API_KEY = ["sk", "live", "1122334455667788"].join("-");
const SYNTHETIC_GH_TOKEN = ["ghp", "syntheticTokenValue987654321"].join("_");
const SYNTHETIC_EMAIL = "synthetic.user@trial.example";
const SYNTHETIC_SSN = ["987", "65", "4321"].join("-");

describe("diagnosticRedaction utility", () => {
  it("redacts Bearer tokens, JWTs, and prefixed API keys", () => {
    const raw = `Auth Bearer ${SYNTHETIC_JWT} token=${SYNTHETIC_API_KEY} git=${SYNTHETIC_GH_TOKEN}`;
    const scrubbed = redactDiagnosticText(raw);

    expect(scrubbed).not.toContain(SYNTHETIC_JWT);
    expect(scrubbed).not.toContain(SYNTHETIC_API_KEY);
    expect(scrubbed).not.toContain(SYNTHETIC_GH_TOKEN);
    expect(scrubbed).toContain(`Bearer ${REDACTED_MARKER}`);
    expect(containsSensitiveDiagnosticData(scrubbed)).toBe(false);
  });

  it("redacts credentials, connection strings, and embedded URL credentials", () => {
    const syntheticDbCreds = ["admin_user", "SuperSecretPass99"].join(":");
    const syntheticJsonSecret = ["json", "secret", "val"].join("-");
    const syntheticInlineKey = ["inline", "key", "val"].join("-");
    const raw = [
      `postgres://${syntheticDbCreds}@db.internal:5432/cadence`,
      "Host=db.internal;Password=AnotherSecret123!;GatewaySecret=gw-secret-val",
      JSON.stringify({
        client_secret: syntheticJsonSecret,
        api_key: syntheticInlineKey,
      }),
    ].join(" | ");

    const scrubbed = redactDiagnosticText(raw);

    expect(scrubbed).not.toContain(syntheticDbCreds);
    expect(scrubbed).not.toContain("AnotherSecret123!");
    expect(scrubbed).not.toContain("gw-secret-val");
    expect(scrubbed).not.toContain(syntheticJsonSecret);
    expect(scrubbed).not.toContain(syntheticInlineKey);
    expect(scrubbed).toContain(`postgres://${REDACTED_MARKER}@db.internal`);
    expect(containsSensitiveDiagnosticData(scrubbed)).toBe(false);
  });

  it("redacts HTTP sensitive headers in both unquoted and JSON-quoted forms", () => {
    const raw = [
      "Authorization: Basic dXNlcjpwYXNz",
      '{"Authorization": "Bearer raw-secret-token", "Cookie": "sid=abc123", "x-signature-token": "sig-999"}',
      "x-api-key: raw-header-key-777",
    ].join("\n");

    const scrubbed = redactDiagnosticText(raw);

    expect(scrubbed).not.toContain("dXNlcjpwYXNz");
    expect(scrubbed).not.toContain("raw-secret-token");
    expect(scrubbed).not.toContain("sid=abc123");
    expect(scrubbed).not.toContain("sig-999");
    expect(scrubbed).not.toContain("raw-header-key-777");
    expect(containsSensitiveDiagnosticData(scrubbed)).toBe(false);
  });

  it("redacts unquoted and JSON-quoted PHI key-value markers, emails, SSNs, and clinical IDs", () => {
    const raw = [
      `patient_name=Synthetic Patient; subject_name: Trial Subject; mrn=MRN-554433; dob=1979-03-14`,
      `{"patient_name": "Quoted Patient", "subject_name": "Quoted Subject", "dob": "1982-11-02", "mrn": "MRN-112233", "ssn": "${SYNTHETIC_SSN}", "email": "${SYNTHETIC_EMAIL}"}`,
      `'first_name': 'Alpha', 'last_name': 'Beta'`,
      `Standalone ${SYNTHETIC_EMAIL} ${SYNTHETIC_SSN} SUBJ-0042 PAT-1234`,
    ].join(" ");

    const scrubbed = redactDiagnosticText(raw);

    for (const marker of [
      "Synthetic Patient",
      "Trial Subject",
      "MRN-554433",
      "1979-03-14",
      "Quoted Patient",
      "Quoted Subject",
      "1982-11-02",
      "MRN-112233",
      "Alpha",
      "Beta",
      SYNTHETIC_EMAIL,
      SYNTHETIC_SSN,
      "SUBJ-0042",
      "PAT-1234",
    ]) {
      expect(scrubbed).not.toContain(marker);
    }
    expect(containsSensitiveDiagnosticData(scrubbed)).toBe(false);
  });

  it("redacts URL query-string secrets and PHI parameters while keeping safe route paths", () => {
    const raw = `GET /api/v1/studies/123?token=${SYNTHETIC_JWT}&api_key=${SYNTHETIC_API_KEY}&patient_name=Synthetic%20Name&mrn=MRN-445566&page=2`;
    const scrubbed = redactDiagnosticText(raw);

    expect(scrubbed).toContain("/api/v1/studies/123?");
    expect(scrubbed).toContain("page=2");
    expect(scrubbed).not.toContain(SYNTHETIC_JWT);
    expect(scrubbed).not.toContain(SYNTHETIC_API_KEY);
    expect(scrubbed).not.toContain("Synthetic%20Name");
    expect(scrubbed).not.toContain("MRN-445566");
    expect(containsSensitiveDiagnosticData(scrubbed)).toBe(false);
  });

  it("enforces maxLength truncation and handles null/empty inputs safely", () => {
    expect(redactDiagnosticText(null)).toBe("");
    expect(redactDiagnosticText(undefined)).toBe("");
    expect(redactDiagnosticText("")).toBe("");
    expect(containsSensitiveDiagnosticData("")).toBe(false);
    expect(containsSensitiveDiagnosticData("Safe operational message")).toBe(
      false
    );

    const longText = "a".repeat(3000);
    expect(redactDiagnosticText(longText, 100)).toHaveLength(100);
  });

  it("formats unknown error shapes without serializing headers or raw payloads", () => {
    expect(formatRedactedDiagnosticError(null)).toBe("Unknown error");
    expect(formatRedactedDiagnosticError(undefined)).toBe("Unknown error");
    expect(
      formatRedactedDiagnosticError(
        new Error(`Failed for ${SYNTHETIC_EMAIL}\n    at stackFrame()`)
      )
    ).toBe(`Error: Failed for ${REDACTED_MARKER}`);

    const formatted = formatRedactedDiagnosticError({
      name: "AxiosError",
      config: { headers: { Authorization: `Bearer ${SYNTHETIC_JWT}` } },
      response: {
        status: 403,
        data: { detail: `Denied for ${SYNTHETIC_SSN}` },
      },
    });
    expect(formatted).toBe(
      `AxiosError: HTTP 403: Denied for ${REDACTED_MARKER}`
    );
    expect(formatted).not.toContain(SYNTHETIC_JWT);
    expect(formatted).not.toContain(SYNTHETIC_SSN);
  });
});
