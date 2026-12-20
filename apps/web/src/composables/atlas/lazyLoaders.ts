import { isDemoBuild } from "../../utils/demoMode";
import { defineLazyOverlay } from "../../utils/lazyOverlay";

export const loadAtlasQueries = () =>
  isDemoBuild() ? Promise.resolve(null) : import("../useAtlasQueries");

let attestationModulePromise: Promise<
  typeof import("../../features/signatures/attestation") | null
> | null = null;

export const loadAttestation = () =>
  (attestationModulePromise ??= isDemoBuild()
    ? Promise.resolve(null)
    : import("../../features/signatures/attestation"));

if (import.meta.env?.MODE === "test") {
  void loadAttestation();
}

export const LazyClinicalSignatureModal = defineLazyOverlay(() =>
  isDemoBuild()
    ? Promise.resolve({
        default: { render: () => null },
      } as unknown as typeof import("../../components/clinical/ClinicalSignatureModalLazy"))
    : import("../../components/clinical/ClinicalSignatureModalLazy")
);
