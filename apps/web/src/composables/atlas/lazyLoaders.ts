import { isDemoBuild } from "../../utils/demoMode";
import { defineLazyOverlay } from "../../utils/lazyOverlay";

export const loadAtlasQueries = () =>
  isDemoBuild() ? Promise.resolve(null) : import("../useAtlasQueries");

export const loadAttestation = () =>
  import("../../features/signatures/attestation");

if (import.meta.env?.MODE === "test") {
  void loadAttestation();
}

/** The shared signing dialog: it asks for the password and one-time code and requests the signature token. */
export const LazySignatureCaptureModal = defineLazyOverlay(
  () => import("../../components/SignatureCaptureModal.vue")
);

export const LazyClinicalSignatureModal = defineLazyOverlay(() =>
  isDemoBuild()
    ? Promise.resolve({
        default: { render: () => null },
      } as unknown as typeof import("../../components/clinical/ClinicalSignatureModalLazy"))
    : import("../../components/clinical/ClinicalSignatureModalLazy")
);
