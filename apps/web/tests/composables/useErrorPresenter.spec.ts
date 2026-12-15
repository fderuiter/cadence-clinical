import { describe, it, expect, vi, afterEach } from "vitest";
import { useErrorPresenter } from "@/composables/useErrorPresenter";
import {
  REDACTED_MARKER,
  containsSensitiveDiagnosticData,
} from "@/utils/diagnosticRedaction";

const SYNTHETIC_JWT = [
  "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9",
  "eyJzdWIiOiJzdWJqLTEyMyIsIm5hbWUiOiJTeW50aGV0aWMifQ",
  "signatureValue1234567890",
].join(".");
const SYNTHETIC_BEARER = `Bearer ${SYNTHETIC_JWT}`;
const SYNTHETIC_API_KEY = ["sk", "test", "998877665544332211"].join("-");
const SYNTHETIC_PASSWORD = ["Password", "SuperSecretPg987!"].join("=");
const SYNTHETIC_EMAIL = "synthetic.subject@clinic.example";
const SYNTHETIC_SSN = ["123", "45", "6789"].join("-");
const SYNTHETIC_MRN = "MRN-987654";

describe("useErrorPresenter composable", () => {
  const { presentError, formatErrorMessage, sanitizeError } =
    useErrorPresenter();

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("replaces internal microservice names with clean clinical domain service names", () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    const rawError =
      "Amendment diff could not be loaded from the Designer service: HTTP 500";
    const presented = presentError(rawError);
    expect(presented).not.toContain("Designer service");
    expect(presented).toContain("protocol design service");
  });

  it("masks internal HTTP URL topologies and stack traces", () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    const stackError = new Error(
      "500 Internal Server Error at http://designer-service:8080/api/v1/diff\n   at Cadence.Apps.Designer.Controllers.DiffController.Get()"
    );
    const presented = presentError(stackError, "Failed to load diff.");
    expect(presented).not.toContain("http://designer-service:8080");
    expect(presented).not.toContain("Cadence.Apps.Designer");
  });

  it("handles Axios/API error objects with detail response", () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    const apiError = {
      response: {
        data: {
          detail: "Validation failed at stage gate in Designer service.",
        },
      },
    };
    const presented = formatErrorMessage(apiError);
    expect(presented).not.toContain("Designer service");
    expect(presented).toContain("protocol design service");
  });

  it("never logs raw Axios error objects, Authorization headers, or payloads to console.error", () => {
    const consoleErrorSpy = vi
      .spyOn(console, "error")
      .mockImplementation(() => {});

    const axiosLikeError = {
      name: "AxiosError",
      message: `Request failed with status 500 for /api/v1/subjects?token=${SYNTHETIC_JWT}&mrn=${SYNTHETIC_MRN}`,
      config: {
        headers: {
          Authorization: SYNTHETIC_BEARER,
          "X-Api-Key": SYNTHETIC_API_KEY,
          Cookie: "cadence_session=raw-session-secret-value",
        },
        data: JSON.stringify({
          patient_name: "Synthetic Subject",
          ssn: SYNTHETIC_SSN,
          email: SYNTHETIC_EMAIL,
        }),
      },
      response: {
        status: 500,
        statusText: "Internal Server Error",
        headers: {
          "set-cookie": "session=secret-cookie-456",
        },
        data: {
          detail: `Failed for patient_name="Synthetic Subject" email=${SYNTHETIC_EMAIL} ${SYNTHETIC_PASSWORD} ${SYNTHETIC_BEARER}`,
        },
      },
    };

    const presented = presentError(axiosLikeError);

    expect(consoleErrorSpy).toHaveBeenCalledTimes(1);
    const loggedArgs = consoleErrorSpy.mock.calls[0];
    // Never pass the raw error object as an argument to console.error
    expect(loggedArgs).toHaveLength(2);
    expect(typeof loggedArgs[1]).toBe("string");
    expect(loggedArgs[1]).not.toBe(axiosLikeError);

    const loggedOutput = loggedArgs.map(String).join(" ");
    for (const marker of [
      SYNTHETIC_JWT,
      SYNTHETIC_BEARER,
      SYNTHETIC_API_KEY,
      "SuperSecretPg987!",
      SYNTHETIC_EMAIL,
      SYNTHETIC_SSN,
      SYNTHETIC_MRN,
      "Synthetic Subject",
      "raw-session-secret-value",
      "secret-cookie-456",
    ]) {
      expect(loggedOutput).not.toContain(marker);
      expect(presented).not.toContain(marker);
    }

    expect(loggedOutput).toContain(REDACTED_MARKER);
    expect(containsSensitiveDiagnosticData(loggedOutput)).toBe(false);
    expect(containsSensitiveDiagnosticData(presented)).toBe(false);
  });

  it("scrubs synthetic PHI and secrets from Error instances and direct sanitizeError calls", () => {
    const consoleErrorSpy = vi
      .spyOn(console, "error")
      .mockImplementation(() => {});

    const err = new Error(
      `Sync error: {"subject_name": "Synthetic Subject", "dob": "1980-05-12", "mrn": "${SYNTHETIC_MRN}"} api_key=${SYNTHETIC_API_KEY} ssn=${SYNTHETIC_SSN}`
    );

    const presented = presentError(err);
    const direct = sanitizeError(
      `Contact ${SYNTHETIC_EMAIL} with ${SYNTHETIC_BEARER} at /api/v1/export?access_token=${SYNTHETIC_API_KEY}`
    );

    const loggedOutput = consoleErrorSpy.mock.calls[0].map(String).join(" ");
    expect(containsSensitiveDiagnosticData(loggedOutput)).toBe(false);
    expect(containsSensitiveDiagnosticData(presented)).toBe(false);
    expect(containsSensitiveDiagnosticData(direct)).toBe(false);
    expect(direct).toContain(REDACTED_MARKER);
  });
});
