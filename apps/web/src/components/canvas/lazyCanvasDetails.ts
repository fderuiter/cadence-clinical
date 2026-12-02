import { defineLazyOverlay } from "../../utils/lazyOverlay";

/**
 * On-demand Clinical Canvas detail components. They are defined once per module rather than inside each component's
 * setup, so the chunk starts loading at import and every inspector or SoA cell shares one async component.
 */

/** Participant details (with the state-change and site-assignment forms), shown once a participant is selected. */
export const LazyInspectorParticipantDetails = defineLazyOverlay(
  () => import("./InspectorParticipantDetails.vue")
);

/** The Schedule of Activities cell popover, mounted only while a cell has it open. */
export const LazySoaCellPopover = defineLazyOverlay(
  () => import("./soaCellPopover")
);
