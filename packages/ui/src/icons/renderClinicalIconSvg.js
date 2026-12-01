import {
  CLINICAL_ICON_STROKE_WIDTH,
  isClinicalShellIconName,
  normalizeClinicalIconSize,
  shouldThrowOnUnknownIcon,
} from "./iconNames.js";
import { CLINICAL_SHELL_ICONS } from "./shellIcons.js";

let registeredRouteIconResolver = null;

/**
 * Registers an optional route-icon lookup table when the full `clinicalIcons.js`
 * barrel is evaluated in SSR/test environments without coupling `renderClinicalIconSvg`
 * to `routeIcons.js` in tree-shaken browser bundles.
 *
 * @param {(name: string) => import("vue").Component | undefined} resolver
 */
export function registerClinicalRouteIconResolver(resolver) {
  registeredRouteIconResolver =
    typeof resolver === "function" ? resolver : null;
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
    const routeComp = registeredRouteIconResolver?.(iconOrName);
    if (typeof routeComp === "function") {
      return routeComp;
    }
  }
  if (shouldThrowOnUnknownIcon()) {
    throw new Error(
      `Unknown ClinicalIcon name "${String(iconOrName)}". Pass a curated lucide-vue-next icon component, supply options.icons, or pass a valid ClinicalShellIconName.`
    );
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

function serializeChildVnode(node) {
  if (!node || typeof node !== "object" || typeof node.type !== "string") {
    return "";
  }
  const tag = node.type;
  const rawProps = node.props || {};
  const attrs = [];
  for (const [key, val] of Object.entries(rawProps)) {
    if (key === "key" || val === undefined || val === null || val === false) {
      continue;
    }
    const attrName = SVG_PROP_ATTR_MAP[key] || key;
    attrs.push(`${attrName}="${escapeAttrValue(val)}"`);
  }
  const attrSuffix = attrs.length > 0 ? ` ${attrs.join(" ")}` : "";
  const childrenMarkup = Array.isArray(node.children)
    ? node.children.map(serializeChildVnode).join("")
    : "";
  return childrenMarkup
    ? `<${tag}${attrSuffix}>${childrenMarkup}</${tag}>`
    : `<${tag}${attrSuffix} />`;
}

/**
 * Renders a curated lucide-vue-next icon into an accessible decorative SVG string
 * (16px or 20px, stroke-width="1.75", aria-hidden="true", focusable="false")
 * for vanilla DOM builders and imperatively constructed widgets.
 *
 * @param {import("vue").Component | string} iconOrName - Curated Lucide icon component or ClinicalIconName.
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

  const outerVnode = iconComp(
    {
      size: resolvedSize,
      strokeWidth: CLINICAL_ICON_STROKE_WIDTH,
      class: mergedClass,
    },
    { slots: {}, attrs: {} }
  );
  const svgVnode =
    outerVnode && typeof outerVnode.type === "function"
      ? outerVnode.type(outerVnode.props || {}, { slots: {}, attrs: {} })
      : outerVnode;

  const childrenMarkup = Array.isArray(svgVnode?.children)
    ? svgVnode.children.map(serializeChildVnode).join("")
    : "";

  return `<svg xmlns="http://www.w3.org/2000/svg" width="${resolvedSize}" height="${resolvedSize}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${CLINICAL_ICON_STROKE_WIDTH}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false" class="${escapeAttrValue(mergedClass)}">${childrenMarkup}</svg>`;
}
