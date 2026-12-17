// @vitest-environment jsdom
import { afterEach, describe, it, expect, vi } from "vitest";
import { createApp, h, nextTick } from "vue";
import axe from "axe-core";
import {
  ClinicalSignatureModal,
  DEFAULT_PART11_SIGNING_MEANINGS,
  normalizeSigningMeanings,
  type Part11AttestationContext,
} from "../index.js";

function buildAttestation(
  overrides: Partial<Part11AttestationContext> = {}
): Part11AttestationContext {
  return {
    recordTitle: "Protocol CADENCE-101 · Amendment 2",
    recordType: "Protocol Version",
    recordVersion: "Version 2.1 · Rev 3",
    recordScope: "CADENCE-101 Global Study",
    siteTimezone: "America/New_York",
    authenticatedSigner: {
      fullName: "Dr. Elena Vance",
      username: "evance",
    },
    verifiedRole: "Sponsor Designer",
    meaningOptions: normalizeSigningMeanings([
      "SPONSOR_APPROVAL",
      "CLINICAL_QC",
      "DATA_LOCK",
    ]),
    ...overrides,
  };
}

describe("ClinicalSignatureModal", () => {
  const mounted: Array<{
    app: ReturnType<typeof createApp>;
    host: HTMLElement;
  }> = [];

  function mountModal(props: Record<string, unknown>) {
    const host = document.createElement("div");
    document.body.appendChild(host);
    const app = createApp({
      render: () => h(ClinicalSignatureModal, props as any),
    });
    app.mount(host);
    mounted.push({ app, host });
    return host;
  }

  afterEach(() => {
    while (mounted.length > 0) {
      const entry = mounted.pop();
      entry?.app.unmount();
      entry?.host.remove();
    }
  });

  it("renders structured two-zone attestation record with locked signer, OIDC role, and UTC + IANA timestamp", () => {
    const host = mountModal({
      isOpen: true,
      attestation: buildAttestation(),
      attestationTimestamp: "2026-12-09T17:56:00Z",
    });

    expect(
      host.querySelector('[data-testid="sig-attestation-band"]')
    ).toBeTruthy();
    expect(
      host
        .querySelector('[data-testid="sig-record-title"]')
        ?.textContent?.trim()
    ).toBe("Protocol CADENCE-101 · Amendment 2");
    expect(
      host
        .querySelector('[data-testid="sig-record-version"]')
        ?.textContent?.trim()
    ).toBe("Version 2.1 · Rev 3");
    expect(
      host.querySelector('[data-testid="sig-authenticated-signer"]')
        ?.textContent
    ).toContain("Dr. Elena Vance (evance)");
    expect(
      host.querySelector('[data-testid="sig-verified-oidc-role"]')?.textContent
    ).toContain("Sponsor Designer (OIDC verified)");
    const timeText =
      host.querySelector('[data-testid="sig-attestation-time"]')?.textContent ||
      "";
    expect(timeText).toContain("2026-12-09 17:56 UTC");
    expect(timeText).toContain("America/New_York");

    // Signer identity and role are read-only/locked by default
    expect(host.querySelector("#sig-signer-name")).toBeNull();
    expect(host.querySelector("#sig-username")).toBeNull();
    expect(host.querySelector("#sig-role")).toBeNull();
  });

  it("displays human-readable signing meanings while emitting exact backend wire codes and scrubbing credentials", async () => {
    const onSubmit = vi.fn();
    const host = mountModal({
      isOpen: true,
      attestation: buildAttestation(),
      onSubmit,
    });

    const reasonSelect = host.querySelector<HTMLSelectElement>("#sig-reason")!;
    const labels = Array.from(reasonSelect.options).map((opt) =>
      opt.textContent?.trim()
    );
    expect(labels).toContain("Sponsor Approval");
    expect(labels).toContain("Clinical Quality Control");
    expect(labels).toContain("Data Lock");
    expect(labels).not.toContain("SPONSOR_APPROVAL");
    expect(labels).not.toContain("DATA_LOCK");

    reasonSelect.value = "SPONSOR_APPROVAL";
    reasonSelect.dispatchEvent(new Event("change"));
    await nextTick();

    expect(
      host.querySelector('[data-testid="sig-binding-statement"]')?.textContent
    ).toContain(
      "Your signature permanently binds to Version 2.1 · Rev 3 as Sponsor Approval."
    );

    const passwordInput =
      host.querySelector<HTMLInputElement>("#sig-password")!;
    const totpInput = host.querySelector<HTMLInputElement>("#sig-totp")!;
    passwordInput.value = "ClinicalSecret!42"; // pragma: allowlist secret
    passwordInput.dispatchEvent(new Event("input"));
    totpInput.value = "654321";
    totpInput.dispatchEvent(new Event("input"));
    await nextTick();

    host.querySelector<HTMLButtonElement>("#btn-confirm-sig")!.click();
    await nextTick();

    expect(onSubmit).toHaveBeenCalledTimes(1);
    expect(onSubmit).toHaveBeenCalledWith({
      username: "evance",
      password: "ClinicalSecret!42", // pragma: allowlist secret
      totp: "654321",
      signerName: "Dr. Elena Vance",
      signerRole: "Sponsor Designer",
      meaningCode: "SPONSOR_APPROVAL",
      meaningLabel: "Sponsor Approval",
    });

    // Credentials scrubbed immediately on submit
    expect(passwordInput.value).toBe("");
    expect(totpInput.value).toBe("");
  });

  it("renders accessible unavailable-signing explanation state, hides credentials, and supports recovery action", async () => {
    const onUnavailableAction = vi.fn();
    const host = mountModal({
      isOpen: true,
      attestation: buildAttestation({
        availability: {
          canSign: false,
          reason:
            "Protocol v2.1 has been superseded by v2.2. Reload to review the latest revision before signing.",
          actionLabel: "Reload Record",
        },
      }),
      "onUnavailable-action": onUnavailableAction,
    });

    const unavailablePanel = host.querySelector(
      '[data-testid="sig-unavailable-panel"]'
    );
    expect(unavailablePanel).toBeTruthy();
    expect(unavailablePanel?.getAttribute("role")).toBe("status");
    expect(unavailablePanel?.textContent).toContain("Signing Unavailable");
    expect(unavailablePanel?.textContent).toContain(
      "Protocol v2.1 has been superseded by v2.2."
    );

    expect(host.querySelector("#sig-password")).toBeNull();
    expect(host.querySelector("#sig-totp")).toBeNull();
    expect(host.querySelector("#sig-reason")).toBeNull();
    expect(host.querySelector("#btn-confirm-sig")).toBeNull();

    const actionBtn = host.querySelector<HTMLButtonElement>(
      "#btn-unavailable-action-sig"
    )!;
    expect(actionBtn).toBeTruthy();
    expect(actionBtn.textContent?.trim()).toBe("Reload Record");
    actionBtn.click();
    await nextTick();
    expect(onUnavailableAction).toHaveBeenCalledTimes(1);
  });

  it("supports Study Designer and Clinical Research Associate roles when allowRoleSelection is opted in", async () => {
    const host = mountModal({
      isOpen: true,
      attestation: buildAttestation({
        verifiedRole: "Study Designer",
        allowRoleSelection: true,
      }),
    });

    const roleSelect = host.querySelector<HTMLSelectElement>("#sig-role")!;
    expect(roleSelect).toBeTruthy();
    expect(roleSelect.value).toBe("Study Designer");

    roleSelect.value = "Clinical Research Associate";
    roleSelect.dispatchEvent(new Event("change"));
    await nextTick();
    expect(roleSelect.value).toBe("Clinical Research Associate");
  });

  it("scrubs typed credentials on cancel and prompts password re-entry on retry after error", async () => {
    const onCancel = vi.fn();
    const host = mountModal({
      isOpen: true,
      attestation: buildAttestation({
        meaningOptions: DEFAULT_PART11_SIGNING_MEANINGS,
      }),
      error: "Identity verification failed: Invalid credentials.",
      onCancel,
    });

    expect(
      host.querySelector('[data-testid="sig-password-reentry-cue"]')
    ).toBeNull();

    host
      .querySelector<HTMLButtonElement>(
        '[data-testid="modal-error-retry-btn"]'
      )!
      .click();
    await nextTick();
    expect(document.activeElement?.id).toBe("sig-password");
    expect(
      host.querySelector('[data-testid="sig-password-reentry-cue"]')
    ).toBeTruthy();

    const passwordInput =
      host.querySelector<HTMLInputElement>("#sig-password")!;
    passwordInput.value = "TypedBeforeCancel!9"; // pragma: allowlist secret
    passwordInput.dispatchEvent(new Event("input"));
    await nextTick();

    host.querySelector<HTMLButtonElement>("#btn-cancel-sig")!.click();
    await nextTick();
    expect(onCancel).toHaveBeenCalledTimes(1);
    expect(passwordInput.value).toBe("");
  });

  it("supports participant offline PIN mode with showTotp=false, defaultMeaningCode, and required customReason when Other is selected", async () => {
    const onSubmit = vi.fn();
    const host = mountModal({
      isOpen: true,
      showTotp: false,
      credentialMode: "pin",
      allowCustomReason: true,
      customReasonLabel: "Additional Note",
      defaultMeaningCode: "Initial Questionnaire Completion",
      attestation: buildAttestation({
        recordTitle: "Daily Symptom Diary",
        recordType: "ePRO Diary",
        authenticatedSigner: {
          fullName: "",
          username: "subject_001",
        },
        verifiedRole: "Participant",
        meaningOptions: [
          {
            code: "Initial Questionnaire Completion",
            label: "Initial Questionnaire Completion",
          },
          { code: "Other", label: "Other (specify below)" },
        ],
      }),
      onSubmit,
    });

    // TOTP hidden, zero editable username input, PIN inputmode & label applied
    expect(host.querySelector("#sig-totp")).toBeNull();
    expect(host.querySelector("#sign-username")).toBeNull();
    expect(
      host.querySelector('label[for="sig-password"]')?.textContent
    ).toContain("Security PIN");

    const pinInput = host.querySelector<HTMLInputElement>("#sig-password")!;
    expect(pinInput.getAttribute("inputmode")).toBe("numeric");
    expect(pinInput.getAttribute("autocomplete")).toBe("off");

    const meaningSelect = host.querySelector<HTMLSelectElement>("#sig-reason")!;
    expect(meaningSelect.value).toBe("Initial Questionnaire Completion");

    // Switching to "Other" requires non-blank customReason before submitting
    meaningSelect.value = "Other";
    meaningSelect.dispatchEvent(new Event("change"));
    await nextTick();

    const customReason =
      host.querySelector<HTMLTextAreaElement>("#sig-reason-custom")!;
    expect(customReason.getAttribute("aria-required")).toBe("true");

    pinInput.value = "246810";
    pinInput.dispatchEvent(new Event("input"));
    customReason.value = "   ";
    customReason.dispatchEvent(new Event("input"));
    await nextTick();

    const confirmBtn =
      host.querySelector<HTMLButtonElement>("#btn-confirm-sig")!;
    confirmBtn.click();
    await nextTick();
    expect(onSubmit).not.toHaveBeenCalled();
    expect(host.querySelector('[role="alert"]')?.textContent).toMatch(
      /custom signing reason/i
    );

    customReason.value = "Corrected morning blood pressure entry";
    customReason.dispatchEvent(new Event("input"));
    await nextTick();

    confirmBtn.click();
    await nextTick();

    expect(onSubmit).toHaveBeenCalledTimes(1);
    expect(onSubmit).toHaveBeenCalledWith({
      username: "subject_001",
      password: "246810",
      totp: null,
      signerName: "subject_001",
      signerRole: "Participant",
      meaningCode: "Other",
      meaningLabel: "Other (specify below)",
      customReason: "Corrected morning blood pressure entry",
    });

    // Both PIN and custom reason scrubbed immediately on submit
    expect(pinInput.value).toBe("");
    expect(customReason.value).toBe("");
  });

  it("has zero axe-core accessibility violations in active and unavailable states", async () => {
    const activeHost = mountModal({
      isOpen: true,
      attestation: buildAttestation(),
    });
    const activeResults = await axe.run(activeHost, {
      rules: { "color-contrast": { enabled: false } },
    });
    expect(activeResults.violations).toEqual([]);

    const unavailableHost = mountModal({
      isOpen: true,
      attestation: buildAttestation({
        availability: {
          canSign: false,
          reason:
            "Your current role (Site CRC) is not authorized for Investigator Certification.",
        },
      }),
    });
    const unavailableResults = await axe.run(unavailableHost, {
      rules: { "color-contrast": { enabled: false } },
    });
    expect(unavailableResults.violations).toEqual([]);
  });
});
