import { STUDY_REF, VERSION_V1_REF, VERSION_V2_REF } from "./shared.js";

export function unpinRef(ref) {
  return String(ref || "")
    .trim()
    .split("@")[0];
}

/** A refused mock request, with the problem details that the kernel answers. */
export function refusal(status, code, title, detail) {
  return { error: { status, problem: { title, status, code, detail } } };
}

/** The kernel's refusal of a change made from a revision that is no longer the version's current one. */
export function revisionConflict(versionRef, version) {
  const pinned = String(versionRef || "").split("@")[1];
  if (!pinned || !version || Number(pinned) === version.revision) {
    return null;
  }
  return refusal(
    409,
    "K.Aggregate.ConcurrencyConflict",
    "Concurrency conflict",
    `Protocol version ${version.number} is at revision ${version.revision}, not ${pinned}. Load it again and repeat the change.`
  );
}

/** A protocol version as the kernel lists it: a new draft at its first revision, unless `fields` say otherwise. */
export function protocolVersion(fields) {
  return {
    parent_version: null,
    status: "Draft",
    content_hash: null,
    amendment_intent: null,
    approval_attestation: null,
    withdrawal_reason: null,
    mask: null,
    revision: 1,
    ...fields,
  };
}

export function buildSeededStudyVersions(studyRef) {
  const cleanStudyRef = unpinRef(studyRef) || STUDY_REF;
  const approved = { study: cleanStudyRef, status: "Approved", revision: 3 };
  return [
    protocolVersion({
      ...approved,
      ref: VERSION_V2_REF,
      number: 2,
      parent_version: VERSION_V1_REF,
      content_hash: "sha256-demo-v2",
      amendment_intent: "Added Week 4 cardiometabolic biomarker panel",
      approval_attestation: "attestation:00000000-0000-0000-0000-000000000802", // deid-ignore
    }),
    protocolVersion({
      ...approved,
      ref: VERSION_V1_REF,
      number: 1,
      content_hash: "sha256-demo-v1",
      approval_attestation: "attestation:00000000-0000-0000-0000-000000000801", // deid-ignore
    }),
  ];
}
