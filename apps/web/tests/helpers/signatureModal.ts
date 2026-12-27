import { flushPromises, type VueWrapper } from "@vue/test-utils";
import { vi } from "vitest";
import * as signatureVerification from "../../src/api/signatureVerification";

/** Synthetic values, never a real credential. */
export const SIGNER_PASSWORD = "SignerPassword123!"; // pragma: allowlist secret
export const SIGNER_CODE = "246810";

/** Submits the shared signature dialog, leaving the one-time code empty unless one is given. */
export async function submitSignatureModal(wrapper: VueWrapper, code = "") {
  await wrapper.find("#sig-password").setValue(SIGNER_PASSWORD);
  await wrapper.find("#sig-totp").setValue(code);
  await wrapper.find("#btn-confirm-sig").trigger("click");
  await flushPromises();
}

/** Mocks the gateway for a signer who has a one-time code set up: a request without the code is refused. */
export function mockStepUpRequiringCode(sigToken: string) {
  return vi
    .spyOn(signatureVerification, "requestStepUpSignature")
    .mockImplementation((async (input: { totp?: string | null }) => {
      if (input.totp !== SIGNER_CODE) throw new Error("Invalid credentials");
      return { sig_token: sigToken };
    }) as never);
}
