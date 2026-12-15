import { createApp } from "vue";
import { describe, it, expect, vi, afterEach } from "vitest";
import { createPinia, defineStore, setActivePinia } from "pinia";
import { stateTrackingPlugin } from "@/stores/plugins.js";
import {
  REDACTED_MARKER,
  containsSensitiveDiagnosticData,
} from "@/utils/diagnosticRedaction";

const SYNTHETIC_JWT = [
  "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9",
  "eyJzdWIiOiJzdWJqLTQ1NiJ9",
  "syntheticSignaturePart9876",
].join(".");
const SYNTHETIC_EMAIL = "synthetic.participant@clinic.example";
const SYNTHETIC_SSN = ["321", "54", "8765"].join("-");
const SYNTHETIC_API_KEY = ["sk", "test", "5566778899001122"].join("-");

interface TrackedStoreInstance {
  actionLoading: boolean;
  actionError: string | null;
  runTrackedAction: () => Promise<void>;
}

function createTrackedStore(
  actionImpl: () => Promise<void>
): TrackedStoreInstance {
  const app = createApp({});
  const pinia = createPinia();
  app.use(pinia);
  pinia.use(stateTrackingPlugin);
  setActivePinia(pinia);

  const storeOptions = {
    actions: {
      runTrackedAction: actionImpl,
    },
    trackActions: {
      runTrackedAction: {
        loading: "actionLoading",
        error: "actionError",
      },
    },
  };

  const useTestStore = defineStore(
    "testDiagnosticPluginStore",
    storeOptions as unknown as Record<string, unknown>
  );

  return useTestStore() as unknown as TrackedStoreInstance;
}

describe("stateTrackingPlugin diagnostic logging hygiene", () => {
  const originalDev = import.meta.env.DEV;

  afterEach(() => {
    import.meta.env.DEV = originalDev;
    vi.restoreAllMocks();
  });

  it("suppresses verbose Pinia lifecycle console.log calls outside DEV mode", async () => {
    import.meta.env.DEV = false;
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});

    const store = createTrackedStore(async () => {});
    await (
      store as unknown as { runTrackedAction: () => Promise<void> }
    ).runTrackedAction();

    expect(logSpy).not.toHaveBeenCalled();

    const failingStore = createTrackedStore(async () => {
      throw new Error(`Failed with Bearer ${SYNTHETIC_JWT} ${SYNTHETIC_EMAIL}`);
    });
    await expect(
      (
        failingStore as unknown as { runTrackedAction: () => Promise<void> }
      ).runTrackedAction()
    ).rejects.toThrow();

    expect(logSpy).not.toHaveBeenCalled();
    const storedError = (failingStore as unknown as { actionError: string })
      .actionError;
    expect(storedError).not.toContain(SYNTHETIC_JWT);
    expect(storedError).not.toContain(SYNTHETIC_EMAIL);
    expect(storedError).toContain(REDACTED_MARKER);
    expect(containsSensitiveDiagnosticData(storedError)).toBe(false);
  });

  it("redacts failed action errors before logging in DEV mode and never logs raw error objects", async () => {
    import.meta.env.DEV = true;
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});

    const rawAxiosError = {
      name: "AxiosError",
      message: `API error for patient_name="Synthetic Subject" email=${SYNTHETIC_EMAIL} ssn=${SYNTHETIC_SSN} api_key=${SYNTHETIC_API_KEY}`,
      config: {
        headers: {
          Authorization: `Bearer ${SYNTHETIC_JWT}`,
        },
      },
    };

    const store = createTrackedStore(async () => {
      throw rawAxiosError;
    });

    await expect(
      (
        store as unknown as { runTrackedAction: () => Promise<void> }
      ).runTrackedAction()
    ).rejects.toBe(rawAxiosError);

    expect(logSpy).toHaveBeenCalled();
    const allLoggedArgs = logSpy.mock.calls.flat();
    expect(allLoggedArgs).not.toContain(rawAxiosError);

    const onErrorLogs = logSpy.mock.calls
      .map((args) => args.map(String).join(" "))
      .filter((line) => line.includes("Action onError"));
    expect(onErrorLogs).toHaveLength(1);

    const combinedLog = onErrorLogs[0];
    const storedError = (store as unknown as { actionError: string })
      .actionError;

    for (const marker of [
      SYNTHETIC_JWT,
      SYNTHETIC_EMAIL,
      SYNTHETIC_SSN,
      SYNTHETIC_API_KEY,
      "Synthetic Subject",
    ]) {
      expect(combinedLog).not.toContain(marker);
      expect(storedError).not.toContain(marker);
    }

    expect(combinedLog).toContain(REDACTED_MARKER);
    expect(containsSensitiveDiagnosticData(combinedLog)).toBe(false);
    expect(containsSensitiveDiagnosticData(storedError)).toBe(false);
  });

  it("ignores AbortError without populating store error state", async () => {
    import.meta.env.DEV = false;
    vi.spyOn(console, "log").mockImplementation(() => {});

    const abortError = new Error("Request aborted");
    abortError.name = "AbortError";

    const store = createTrackedStore(async () => {
      throw abortError;
    });

    await expect(
      (
        store as unknown as { runTrackedAction: () => Promise<void> }
      ).runTrackedAction()
    ).rejects.toThrow("Request aborted");

    expect((store as unknown as { actionLoading: boolean }).actionLoading).toBe(
      false
    );
    expect(
      (store as unknown as { actionError: unknown }).actionError
    ).toBeNull();
  });
});
