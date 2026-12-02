import { defineLazyOverlay } from "../../../utils/lazyOverlay";

/** The curriculum authoring modal, loaded on first open; defined once per module so every console shares it. */
export const LazyTrainingCurriculumAuthorModal = defineLazyOverlay(
  () => import("./TrainingCurriculumAuthorModal.vue")
);
