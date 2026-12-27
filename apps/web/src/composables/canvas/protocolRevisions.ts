import {
  assertionErrorCode,
  unversioned,
  type KernelSchemas,
} from "../../api/kernel/shared";

type ProtocolVersion = KernelSchemas["Kernel_KernelProtocolVersionResponse"];

const BASIS_ORDER = ["Draft", "InReview", "Approved"];

/**
 * The NodeRef pinned to the revision the person has on screen (`kind:<uuid>@<revision>`). The kernel refuses a change
 * sent with it when the record has moved since. Without a revision the NodeRef stays as it is.
 */
export function pinnedTo(
  nodeRef: string,
  revision: number | string | null | undefined
): string {
  return revision ? `${unversioned(nodeRef)}@${revision}` : nodeRef;
}

/** True when the kernel refused a change because someone else changed the record first. */
export function isRevisionConflict(error: unknown): boolean {
  return assertionErrorCode(error) === "K.Aggregate.ConcurrencyConflict";
}

/**
 * The version an import changes or forks, in the kernel's order of choice, pinned to the revision on screen.
 * Empty when the study has none, or when one is hidden and the choice can't be told from here.
 */
export function importBasisOf(
  versions: readonly Partial<ProtocolVersion>[]
): string {
  if (versions.length === 0 || versions.some((v) => !v.ref)) return "";
  const basis =
    BASIS_ORDER.map((status) => versions.find((v) => v.status === status)).find(
      Boolean
    ) ?? versions[0];
  return basis?.ref && basis.revision
    ? pinnedTo(basis.ref, basis.revision)
    : "";
}
