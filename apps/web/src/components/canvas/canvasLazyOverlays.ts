import type { executePaletteTarget as ExecutePaletteTargetFn } from "../../canvas/palette";
import { defineLazyOverlay } from "../../utils/lazyOverlay";

let paletteExecutor: typeof ExecutePaletteTargetFn | null = null;
export function getPaletteExecutor() {
  return paletteExecutor;
}

export const CanvasFormWorkspace = defineLazyOverlay(
  () => import("./CanvasFormWorkspace.vue")
);
export const CanvasPalette = defineLazyOverlay(async () => {
  const [comp, palette] = await Promise.all([
    import("./CanvasPalette.vue"),
    import("../../canvas/palette"),
  ]);
  paletteExecutor = palette.executePaletteTarget;
  return comp;
});
export const EntityPeekDrawerHost = defineLazyOverlay(
  () => import("./EntityPeekDrawerHost.vue")
);
export const SignOutConfirmModal = defineLazyOverlay(
  () => import("../shell/LazySignOutConfirmModal.js")
);
export const StudyDirectoryPanel = defineLazyOverlay(
  () => import("./StudyDirectoryPanel.vue")
);
export const ExportsSection = defineLazyOverlay(
  () => import("./ExportsSection.vue")
);
export const LocksSection = defineLazyOverlay(
  () => import("./LocksSection.vue")
);
export const ValidationSection = defineLazyOverlay(
  () => import("./ValidationSection.vue")
);
export const ParticipantRecord = defineLazyOverlay(
  () => import("./ParticipantRecord.vue")
);
export const ParticipantsSection = defineLazyOverlay(
  () => import("./ParticipantsSection.vue")
);
export const ProtocolVersionsSection = defineLazyOverlay(
  () => import("./ProtocolVersionsSection.vue")
);
export const ScheduleOfActivitiesSection = defineLazyOverlay(
  () => import("./ScheduleOfActivitiesSection.vue")
);
export const SitesSection = defineLazyOverlay(
  () => import("./SitesSection.vue")
);
export const QueriesSection = defineLazyOverlay(
  () => import("./QueriesSection.vue")
);
export const SiteActivationPanel = defineLazyOverlay(
  () => import("../clinical/SiteActivationPanel.vue")
);
export const CtmsGreenlightSection = defineLazyOverlay(
  () => import("../clinical/CtmsGreenlightSection.vue")
);
export const CtmsMilestonesSection = defineLazyOverlay(
  () => import("../clinical/CtmsMilestonesSection.vue")
);
export const CtmsDelegationSection = defineLazyOverlay(
  () => import("../clinical/CtmsDelegationSection.vue")
);
export const CtmsMonitoringSection = defineLazyOverlay(
  () => import("../clinical/CtmsMonitoringSection.vue")
);
export const RtsmSupplySection = defineLazyOverlay(
  () => import("../clinical/RtsmSupplySection.vue")
);
export const ProposalReview = defineLazyOverlay(
  () => import("../ai/ProposalReview.vue")
);
export const DocumentManagerView = defineLazyOverlay(
  () => import("../../views/DocumentManagerView.vue")
);
export const ObservationView = defineLazyOverlay(
  () => import("../../views/ObservationView.vue")
);
export const StudyTrainingView = defineLazyOverlay(
  () => import("../../views/StudyTrainingView.vue")
);
