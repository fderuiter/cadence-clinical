import { Bell } from "./vectors/bell.js";
import { HelpCircle } from "./vectors/circle-question-mark.js";
import { Globe } from "./vectors/globe.js";
import { Info } from "./vectors/info.js";
import { Menu } from "./vectors/menu.js";
import { Search } from "./vectors/search.js";
import { X } from "./vectors/x.js";
import {
  CLINICAL_SHELL_ICON_NAMES,
  isClinicalShellIconName,
} from "./iconNames.js";

export { CLINICAL_SHELL_ICON_NAMES, isClinicalShellIconName };

/**
 * Boot- and shell-scoped clinical icons shared by navigation chrome and overlays.
 * Kept minimal and separate from routeIcons.js so route closures stay lean.
 */
export const CLINICAL_SHELL_ICONS = {
  bell: Bell,
  globe: Globe,
  "help-circle": HelpCircle,
  info: Info,
  menu: Menu,
  search: Search,
  x: X,
};
