import {
  CLINICAL_ICON_STROKE_WIDTH,
  isClinicalShellIconName,
  normalizeClinicalIconSize,
  shouldThrowOnUnknownIcon,
} from "./iconNames.js";
import { CLINICAL_SHELL_ICONS } from "./shellIcons.js";

let routeResolver = null;

export function registerClinicalRouteIconResolver(fn) {
  routeResolver = fn;
}

function resolveSvgIconComponent(iconOrName, icons) {
  if (typeof iconOrName === "function") {
    return iconOrName;
  }
  if (typeof iconOrName === "string") {
    if (icons && typeof icons[iconOrName] === "function") {
      return icons[iconOrName];
    }
    if (isClinicalShellIconName(iconOrName)) {
      return CLINICAL_SHELL_ICONS[iconOrName];
    }
    const routeIcon = routeResolver?.(iconOrName);
    if (typeof routeIcon === "function") {
      return routeIcon;
    }
  }
  if (shouldThrowOnUnknownIcon()) {
    throw new Error(`Unknown ClinicalIcon name "${String(iconOrName)}".`);
  }
  return CLINICAL_SHELL_ICONS.info;
}

const SVG_PROP_ATTR_MAP = {
  strokeWidth: "stroke-width",
  strokeLinecap: "stroke-linecap",
  strokeLinejoin: "stroke-linejoin",
  fillRule: "fill-rule",
  clipRule: "clip-rule",
};

function escapeAttrValue(value) {
  return String(value)
    .replace(/&/g, "&amp;")
    .replace(/"/g, "&quot;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;");
}

function serializeAttributes(rawProps) {
  if (!rawProps) return "";
  let out = "";
  for (const [key, val] of Object.entries(rawProps)) {
    if (key !== "key" && val !== undefined && val !== null && val !== false) {
      out += ` ${SVG_PROP_ATTR_MAP[key] || key}="${escapeAttrValue(val)}"`;
    }
  }
  return out;
}

function serializeSvgChild(entry) {
  if (Array.isArray(entry)) {
    return typeof entry[0] === "string"
      ? `<${entry[0]}${serializeAttributes(entry[1])} />`
      : "";
  }
  if (!entry || typeof entry.type !== "string") return "";
  const inner = Array.isArray(entry.children)
    ? entry.children.map(serializeSvgChild).join("")
    : "";
  const head = `${entry.type}${serializeAttributes(entry.props)}`;
  return inner ? `<${head}>${inner}</${entry.type}>` : `<${head} />`;
}

/**
 * Renders a curated vector icon into an accessible decorative SVG string
 * (16px or 20px, stroke-width="1.75", aria-hidden="true", focusable="false")
 * for vanilla DOM builders and imperatively constructed widgets.
 *
 * @param {import("vue").Component | string} iconOrName - Curated vector icon component or ClinicalIconName.
 * @param {{ size?: number | string, className?: string, icons?: Record<string, import("vue").Component> }} [options={}]
 * @returns {string}
 */
export function renderClinicalIconSvg(iconOrName, options = {}) {
  const iconComp = resolveSvgIconComponent(iconOrName, options.icons);
  const resolvedSize = normalizeClinicalIconSize(options.size ?? 16);
  const extraClass =
    typeof options.className === "string" ? options.className.trim() : "";
  const mergedClass = extraClass
    ? `clinical-icon ${extraClass}`
    : "clinical-icon";

  const nodes = Array.isArray(iconComp.iconNode)
    ? iconComp.iconNode
    : iconComp(
        {
          size: resolvedSize,
          strokeWidth: CLINICAL_ICON_STROKE_WIDTH,
          class: mergedClass,
        },
        { slots: {}, attrs: {} }
      )?.children;
  const childrenMarkup = Array.isArray(nodes)
    ? nodes.map(serializeSvgChild).join("")
    : "";

  return `<svg xmlns="http://www.w3.org/2000/svg" width="${resolvedSize}" height="${resolvedSize}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${CLINICAL_ICON_STROKE_WIDTH}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false" class="${escapeAttrValue(mergedClass)}">${childrenMarkup}</svg>`;
}
