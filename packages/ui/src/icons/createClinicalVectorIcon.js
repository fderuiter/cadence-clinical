/**
 * @license ISC AND MIT
 * Copyright (c) 2013-2026 Cole Bemis; Copyright (c) 2026 Lucide Contributors.
 */
/*
 * Full ISC and MIT license text is recorded in ./LICENSE.md and reproduced below:
 *
 * ISC License
 *
 * Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2026 as part of Feather (MIT).
 * All other copyright (c) for Lucide are held by Lucide Contributors 2026.
 *
 * Permission to use, copy, modify, and/or distribute this software for any
 * purpose with or without fee is hereby granted, provided that the above
 * copyright notice and this permission notice appear in all copies.
 *
 * THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 * WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 * MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 * ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 * WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 * ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 * OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
 *
 * ---
 *
 * The MIT License (MIT) (for portions derived from Feather)
 *
 * Copyright (c) 2013-2026 Cole Bemis
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy
 * of this software and associated documentation files (the "Software"), to deal
 * in the Software without restriction, including without limitation the rights
 * to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all
 * copies or substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 * FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 * AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 * LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 * SOFTWARE.
 */

import { h } from "vue";

export const DEFAULT_VECTOR_SVG_ATTRIBUTES = {
  xmlns: "http://www.w3.org/2000/svg",
  width: 24,
  height: 24,
  viewBox: "0 0 24 24",
  fill: "none",
  stroke: "currentColor",
  "stroke-width": 2,
  "stroke-linecap": "round",
  "stroke-linejoin": "round",
};

function mergeClasses(...classes) {
  const out = [];
  for (const raw of classes) {
    const token = raw ? String(raw).trim() : "";
    if (token && !out.includes(token)) out.push(token);
  }
  return out.join(" ");
}

function hasA11yProp(props) {
  for (const prop in props) {
    if (prop.startsWith("aria-") || prop === "role" || prop === "title") {
      return true;
    }
  }
  return false;
}

/**
 * Creates a lightweight, tree-shakeable Vue functional SVG icon component from
 * a canonical icon slug and `[tagName, attributes]` vector node tuple list.
 *
 * @param {string} iconName
 * @param {readonly (readonly [string, Record<string, string | number>])[]} iconNode
 */
export function createClinicalVectorIcon(iconName, iconNode) {
  const slug = iconName
    ? iconName.replace(/([a-z0-9])([A-Z])/g, "$1-$2").toLowerCase()
    : "";
  const iconClassTokens = slug
    ? [`lucide-${slug.replace(/-(\d)/g, "$1")}-icon`, `lucide-${slug}`]
    : ["lucide-icon"];

  const VectorIcon = (rawProps, context) => {
    const slots = context?.slots || {};
    const {
      absoluteStrokeWidth,
      "absolute-stroke-width": absKebab,
      strokeWidth,
      "stroke-width": strokeKebab,
      size = 24,
      color = "currentColor",
      ...restProps
    } = { ...(context?.attrs || {}), ...(rawProps || {}) };

    const baseStroke = strokeWidth || strokeKebab || 2;
    const isAbs =
      absoluteStrokeWidth === "" ||
      absKebab === "" ||
      absoluteStrokeWidth === true ||
      absKebab === true;
    const hasSlot = typeof slots.default === "function";

    return h(
      "svg",
      {
        ...DEFAULT_VECTOR_SVG_ATTRIBUTES,
        ...restProps,
        width: size,
        height: size,
        stroke: color,
        "stroke-width": isAbs
          ? (Number(baseStroke) * 24) / Number(size)
          : baseStroke,
        class: mergeClasses("lucide", restProps.class, ...iconClassTokens),
        ...(!hasSlot && !hasA11yProp(restProps) && { "aria-hidden": "true" }),
      },
      [
        ...iconNode.map(([tag, childAttrs]) => h(tag, childAttrs)),
        ...(hasSlot ? [slots.default()] : []),
      ]
    );
  };

  VectorIcon.iconName = iconName;
  VectorIcon.iconNode = iconNode;
  return VectorIcon;
}
