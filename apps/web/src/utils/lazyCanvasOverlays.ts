import { defineLazyOverlay } from "./lazyOverlay";

export const LazySignatureCaptureModal = defineLazyOverlay(
  () => import("../components/SignatureCaptureModal.vue")
);

export const LazySoaCellPopover = defineLazyOverlay(
  () => import("../components/canvas/SoaCellPopover.vue")
);
