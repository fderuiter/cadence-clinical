import { defineLazyOverlay } from "./lazyOverlay";

export const LazySignatureCaptureModal = defineLazyOverlay(
  () => import("../components/SignatureCaptureModal.vue")
);
