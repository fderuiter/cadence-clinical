// Keeps the signature form locked for as long as a signature is being checked.
import { state } from "../stores/state.js";

let latestSubmission = 0;

/**
 * Locks the form before the first await: a form that locks later drops what is typed
 * until then, and the last attempt's error would still look like this one's answer.
 */
export async function withSignatureFormLocked(submit) {
  const submission = ++latestSubmission;
  state.signatureBusy = true;
  state.modalError = "";
  try {
    return await submit();
  } finally {
    // A form that was closed and used again belongs to the later submission.
    if (submission === latestSubmission) state.signatureBusy = false;
  }
}
