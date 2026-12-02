import {
  CLINICAL_ICON_NAMES,
  CLINICAL_ICON_STROKE_WIDTH,
  CLINICAL_ROUTE_ICON_NAMES,
  CLINICAL_SHELL_ICON_NAMES,
  isClinicalIconName,
  isClinicalRouteIconName,
  isClinicalShellIconName,
  normalizeClinicalIconSize,
  shouldThrowOnUnknownIcon,
} from "./iconNames.js";
import { getLazyClinicalRouteIcon } from "./routeIconLoader.js";
import { CLINICAL_SHELL_ICONS } from "./shellIcons.js";

export {
  CLINICAL_SHELL_ICONS,
  CLINICAL_SHELL_ICON_NAMES,
  CLINICAL_ROUTE_ICON_NAMES,
  CLINICAL_ICON_NAMES,
  CLINICAL_ICON_STROKE_WIDTH,
  isClinicalShellIconName,
  isClinicalRouteIconName,
  isClinicalIconName,
  normalizeClinicalIconSize,
  shouldThrowOnUnknownIcon,
};

/**
 * Resolves a registered clinical vector icon component by ClinicalIconName.
 * Shell icons resolve synchronously while route icons lazy-load via `routeIcons.js`.
 * Throws in development and test environments when an unknown icon name is supplied.
 *
 * @param {string} name
 * @returns {import("vue").Component}
 */
export function resolveClinicalIcon(name = "info") {
  if (isClinicalShellIconName(name)) {
    return CLINICAL_SHELL_ICONS[name];
  }
  if (isClinicalRouteIconName(name)) {
    return getLazyClinicalRouteIcon(name);
  }
  if (shouldThrowOnUnknownIcon()) {
    throw new Error(
      `Unknown ClinicalIcon name "${String(name)}". Register a curated vector icon in packages/ui/src/icons/ or pass a valid ClinicalIconName.`
    );
  }
  return CLINICAL_SHELL_ICONS.info;
}
