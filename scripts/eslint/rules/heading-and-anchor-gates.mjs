export const noUnguardedFragmentLinks = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow raw <a href='#...'> fragment links without @click.prevent; use ClinicalAnchorLink from ui instead.",
    },
    schema: [],
    messages: {
      useClinicalAnchorLink:
        "Raw fragment link <a href='#...'> breaks hash-history routing and sticky-chrome focus handoff. Use <ClinicalAnchorLink> from 'ui' (or guard with @click.prevent and handoffFocus).",
    },
  },
  create(context) {
    const filename = context.filename || context.getFilename?.() || "";
    if (filename.endsWith("ClinicalAnchorLink.vue")) {
      return {};
    }
    return {
      Program() {
        const templateBody = context.sourceCode?.ast?.templateBody;
        if (!templateBody) return;
        function visit(node) {
          if (!node || typeof node !== "object") return;
          if (node.type === "VElement" && node.rawName === "a") {
            const attrs = node.startTag?.attributes || [];
            const hasFragmentHref = attrs.some((attr) => {
              if (!attr.directive && attr.key?.name === "href") {
                return (
                  typeof attr.value?.value === "string" &&
                  attr.value.value.startsWith("#")
                );
              }
              if (
                attr.directive &&
                attr.key?.name?.name === "bind" &&
                attr.key?.argument?.name === "href" &&
                attr.value?.expression?.type === "Literal"
              ) {
                return (
                  typeof attr.value.expression.value === "string" &&
                  attr.value.expression.value.startsWith("#")
                );
              }
              return false;
            });
            const hasClickPrevent = attrs.some(
              (attr) =>
                attr.directive &&
                attr.key?.name?.name === "on" &&
                attr.key?.argument?.name === "click" &&
                Array.isArray(attr.key?.modifiers) &&
                attr.key.modifiers.some((m) => (m?.name || m) === "prevent")
            );
            if (hasFragmentHref && !hasClickPrevent) {
              context.report({
                node: node.startTag,
                messageId: "useClinicalAnchorLink",
              });
            }
          }
          if (Array.isArray(node.children)) {
            for (const child of node.children) visit(child);
          }
        }
        visit(templateBody);
      },
    };
  },
};

function getDirective(node, name) {
  return (node.startTag?.attributes || []).find(
    (attr) => attr.directive && attr.key?.name?.name === name
  );
}

function hasStaticAttr(node, name, expectedValue) {
  return (node.startTag?.attributes || []).some(
    (attr) =>
      !attr.directive &&
      attr.key?.name === name &&
      (expectedValue === undefined || attr.value?.value === expectedValue)
  );
}

function getBoundExpression(node, attrName) {
  const match = (node.startTag?.attributes || []).find(
    (attr) =>
      attr.directive &&
      attr.key?.name?.name === "bind" &&
      attr.key?.argument?.name === attrName
  );
  return match ? match.value?.expression || null : undefined;
}

function toKebabCase(str) {
  return str.replace(/[A-Z]/g, (m) => `-${m.toLowerCase()}`);
}

function isPropExplicitlyFalse(node, propName) {
  const kebab = toKebabCase(propName);
  return (node.startTag?.attributes || []).some((attr) => {
    if (!attr.directive || attr.key?.name?.name !== "bind") return false;
    const arg = attr.key?.argument?.name;
    if (arg !== propName && arg !== kebab) return false;
    return (
      attr.value?.expression?.type === "Literal" &&
      attr.value.expression.value === false
    );
  });
}

function isPropTruthy(node, propName) {
  const kebab = toKebabCase(propName);
  return (node.startTag?.attributes || []).some((attr) => {
    if (!attr.directive) {
      if (attr.key?.name !== propName && attr.key?.name !== kebab) return false;
      return attr.value === null || attr.value?.value !== "false";
    }
    if (attr.key?.name?.name === "bind") {
      const arg = attr.key?.argument?.name;
      if (arg !== propName && arg !== kebab) return false;
      return !(
        attr.value?.expression?.type === "Literal" &&
        attr.value.expression.value === false
      );
    }
    return false;
  });
}

function hasPropValue(node, propName) {
  const kebab = toKebabCase(propName);
  return (node.startTag?.attributes || []).some((attr) => {
    if (!attr.directive) {
      return (
        (attr.key?.name === propName || attr.key?.name === kebab) &&
        Boolean(attr.value?.value)
      );
    }
    if (attr.key?.name?.name === "bind") {
      const arg = attr.key?.argument?.name;
      return arg === propName || arg === kebab;
    }
    return false;
  });
}

function getStaticPropString(node, propName) {
  const kebab = toKebabCase(propName);
  for (const attr of node.startTag?.attributes || []) {
    if (
      !attr.directive &&
      (attr.key?.name === propName || attr.key?.name === kebab)
    ) {
      return attr.value?.value ?? null;
    }
    if (
      attr.directive &&
      attr.key?.name?.name === "bind" &&
      (attr.key?.argument?.name === propName ||
        attr.key?.argument?.name === kebab) &&
      attr.value?.expression?.type === "Literal" &&
      typeof attr.value.expression.value === "string"
    ) {
      return attr.value.expression.value;
    }
  }
  return null;
}

function getSlotName(node) {
  if (!node || node.type !== "VElement" || node.rawName !== "template") {
    return null;
  }
  const slotDir = getDirective(node, "slot");
  if (!slotDir) return null;
  return slotDir.key?.argument?.name || "default";
}

function isCustomComponentElement(node) {
  if (!node || node.type !== "VElement") return false;
  const name = node.rawName || "";
  if (
    name === "template" ||
    name === "slot" ||
    name === "component" ||
    name === "transition" ||
    name === "Transition" ||
    name === "keep-alive" ||
    name === "KeepAlive"
  ) {
    return false;
  }
  return /^[A-Z]/.test(name) || name.includes("-");
}

function extractDynamicHeadingLevels(node) {
  if (node.rawName !== "component") return null;
  const isAttr = (node.startTag?.attributes || []).find(
    (attr) =>
      (attr.directive &&
        attr.key?.name?.name === "bind" &&
        attr.key?.argument?.name === "is") ||
      (!attr.directive && attr.key?.name === "is")
  );
  if (!isAttr) return null;

  const levels = [];
  function collectHeadingLiterals(expr) {
    if (!expr || typeof expr !== "object") return;
    if (
      expr.type === "Literal" &&
      typeof expr.value === "string" &&
      /^h[1-6]$/.test(expr.value)
    ) {
      levels.push(Number(expr.value.slice(1)));
    } else if (expr.type === "ConditionalExpression") {
      collectHeadingLiterals(expr.consequent);
      collectHeadingLiterals(expr.alternate);
    } else if (expr.type === "LogicalExpression") {
      collectHeadingLiterals(expr.left);
      collectHeadingLiterals(expr.right);
    }
  }

  if (
    !isAttr.directive &&
    typeof isAttr.value?.value === "string" &&
    /^h[1-6]$/.test(isAttr.value.value)
  ) {
    levels.push(Number(isAttr.value.value.slice(1)));
  } else if (isAttr.directive) {
    collectHeadingLiterals(isAttr.value?.expression);
  }
  return levels.length > 0 ? [...new Set(levels)] : null;
}

function isGuaranteedNonEmptyFor(vForDirective) {
  const right = vForDirective?.value?.expression?.right;
  if (!right || typeof right !== "object") return false;
  if (right.type === "Literal" && typeof right.value === "number") {
    return right.value >= 1;
  }
  if (right.type === "ArrayExpression") {
    return Array.isArray(right.elements) && right.elements.length > 0;
  }
  return false;
}

function classifyVisibility(node) {
  if (
    hasStaticAttr(node, "aria-hidden", "true") ||
    hasStaticAttr(node, "hidden")
  ) {
    return "always-hidden";
  }
  const boundHidden = getBoundExpression(node, "hidden");
  const boundAriaHidden = getBoundExpression(node, "aria-hidden");
  if (
    (boundHidden?.type === "Literal" && boundHidden.value === true) ||
    (boundAriaHidden?.type === "Literal" &&
      (boundAriaHidden.value === true || boundAriaHidden.value === "true"))
  ) {
    return "always-hidden";
  }

  const vShow = getDirective(node, "show");
  const hasConditionalShow =
    Boolean(vShow) &&
    !(
      vShow.value?.expression?.type === "Literal" &&
      Boolean(vShow.value.expression.value) === true
    );
  const hasDynamicHidden =
    boundHidden !== undefined &&
    !(boundHidden?.type === "Literal" && boundHidden.value === false);
  const hasDynamicAriaHidden =
    boundAriaHidden !== undefined &&
    !(
      boundAriaHidden?.type === "Literal" &&
      (boundAriaHidden.value === false || boundAriaHidden.value === "false")
    );

  if (hasConditionalShow || hasDynamicHidden || hasDynamicAriaHidden) {
    return "conditionally-hidden";
  }
  return "visible";
}

export const consistentHeadingHierarchy = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow skipped heading level increments (e.g. h1 -> h3, h2 -> h4, h3 -> h5) across all rendered conditional branches within Vue SFC templates.",
    },
    schema: [],
    messages: {
      skippedHeadingLevel:
        "Skipped heading level from <{{prev}}> to <{{current}}>{{branchContext}} (expected <{{expected}}> or higher-level section heading).",
      omittedConditionalHeading:
        "Heading <{{current}}> follows an optional <{{omitted}}> branch without a fallback heading when that branch is absent (expected <{{omitted}}> or an unconditional section heading).",
    },
  },
  create(context) {
    return {
      Program() {
        const templateBody = context.sourceCode?.ast?.templateBody;
        if (!templateBody) return;

        const reportedNodes = new WeakSet();
        let minRootLevel = Infinity;

        function reportOnce(targetNode, descriptor) {
          const reportKey = targetNode?.startTag || targetNode;
          if (!reportKey || reportedNodes.has(reportKey)) return;
          reportedNodes.add(reportKey);
          context.report({
            node: reportKey,
            ...descriptor,
          });
        }

        function checkHeadingLevels(node, candidateLevels, states) {
          const numericStates = [...states]
            .filter((s) => s !== null)
            .sort((a, b) => a - b);

          for (const level of candidateLevels) {
            if (states.has(null) && level < minRootLevel) {
              minRootLevel = level;
            }

            const violatingPrev = numericStates.find(
              (prev) => level > prev + 1
            );
            if (violatingPrev !== undefined) {
              const hasValidPath = numericStates.some(
                (prev) => level <= prev + 1
              );
              reportOnce(node, {
                messageId: "skippedHeadingLevel",
                data: {
                  prev: `h${violatingPrev}`,
                  current: `h${level}`,
                  expected: `h${violatingPrev + 1}`,
                  branchContext: hasValidPath
                    ? " when a conditional branch is absent"
                    : "",
                },
              });
              return;
            }

            if (
              states.has(null) &&
              numericStates.length > 0 &&
              level > minRootLevel
            ) {
              reportOnce(node, {
                messageId: "omittedConditionalHeading",
                data: {
                  current: `h${level}`,
                  omitted: `h${minRootLevel}`,
                },
              });
              return;
            }
          }
        }

        function evalOverlayComponent(el, inStates) {
          const isModal =
            el.rawName === "ClinicalModal" || el.rawName === "clinical-modal";
          const isDrawer =
            el.rawName === "ClinicalDrawer" || el.rawName === "clinical-drawer";
          const showHeader = !isPropExplicitlyFalse(el, "showHeader");
          const headerSlot = (el.children || []).find(
            (child) => getSlotName(child) === "header"
          );
          let bodyStates = new Set(inStates);

          if (showHeader) {
            if (headerSlot) {
              bodyStates = evalElement(headerSlot, bodyStates);
            } else if (isModal || (isDrawer && hasPropValue(el, "title"))) {
              checkHeadingLevels(el, [2], bodyStates);
              bodyStates = new Set([2]);
            }
          }

          const remainingChildren = (el.children || []).filter(
            (child) => child !== headerSlot
          );
          const openOutStates = evalChildren(
            remainingChildren,
            bodyStates,
            false
          );
          return new Set([...inStates, ...openOutStates]);
        }

        function evalDataTableComponent(el, inStates) {
          let tableStates = new Set(inStates);
          if (!isPropTruthy(el, "hideHeader")) {
            const headingTag = getStaticPropString(el, "headingLevel") || "h3";
            if (/^h[1-6]$/.test(headingTag)) {
              const lvl = Number(headingTag.slice(1));
              checkHeadingLevels(el, [lvl], tableStates);
              tableStates = new Set([lvl]);
            }
          }
          const slotOutStates = evalChildren(
            el.children || [],
            tableStates,
            true
          );
          return new Set([...tableStates, ...slotOutStates]);
        }

        function evalEmptyStateComponent(el, inStates) {
          let emptyStates = new Set(inStates);
          const headingTag = getStaticPropString(el, "headingLevel") || "h3";
          if (/^h[1-6]$/.test(headingTag)) {
            const lvl = Number(headingTag.slice(1));
            checkHeadingLevels(el, [lvl], emptyStates);
            emptyStates = new Set([lvl]);
          }
          const slotOutStates = evalChildren(
            el.children || [],
            emptyStates,
            true
          );
          return new Set([...emptyStates, ...slotOutStates]);
        }

        function evalMediaPlayerComponent(el, inStates) {
          checkHeadingLevels(el, [3], inStates);
          const playerStates = new Set([3]);
          const slotOutStates = evalChildren(
            el.children || [],
            playerStates,
            true
          );
          return new Set([...playerStates, ...slotOutStates]);
        }

        function evalSuspenseComponent(el, inStates) {
          const children = el.children || [];
          const fallbackSlot = children.find(
            (child) => getSlotName(child) === "fallback"
          );
          const defaultChildren = children.filter(
            (child) => child !== fallbackSlot
          );
          const defaultOut = evalChildren(defaultChildren, inStates, false);
          if (fallbackSlot) {
            const fallbackOut = evalElement(fallbackSlot, inStates);
            return new Set([...defaultOut, ...fallbackOut]);
          }
          return new Set([...inStates, ...defaultOut]);
        }

        function evalSingleElement(el, inStates) {
          const name = el.rawName || "";
          if (
            name === "ClinicalModal" ||
            name === "clinical-modal" ||
            name === "ClinicalDrawer" ||
            name === "clinical-drawer"
          ) {
            return evalOverlayComponent(el, inStates);
          }
          if (name === "ClinicalDataTable" || name === "clinical-data-table") {
            return evalDataTableComponent(el, inStates);
          }
          if (name === "EmptyState" || name === "empty-state") {
            return evalEmptyStateComponent(el, inStates);
          }
          if (name === "MediaPlayer" || name === "media-player") {
            return evalMediaPlayerComponent(el, inStates);
          }
          if (name === "Suspense" || name === "suspense") {
            return evalSuspenseComponent(el, inStates);
          }
          if (name === "Teleport" || name === "teleport") {
            const teleportOut = evalChildren(
              el.children || [],
              inStates,
              false
            );
            return new Set([...inStates, ...teleportOut]);
          }

          let states = new Set(inStates);
          let candidateLevels = null;
          if (el.type === "VElement" && /^h[1-6]$/.test(name)) {
            candidateLevels = [Number(name.slice(1))];
          } else if (el.type === "VElement") {
            candidateLevels = extractDynamicHeadingLevels(el);
          }

          if (candidateLevels) {
            checkHeadingLevels(el, candidateLevels, states);
            states = new Set(candidateLevels);
          }

          const treatNamedSlotsAsOptional = isCustomComponentElement(el);
          return evalChildren(
            el.children || [],
            states,
            treatNamedSlotsAsOptional
          );
        }

        function evalElement(el, inStates) {
          const visibility = classifyVisibility(el);
          if (visibility === "always-hidden") {
            evalSingleElement(el, inStates);
            return new Set(inStates);
          }

          const vFor = getDirective(el, "for");
          if (vFor) {
            const iter1 = evalSingleElement(el, inStates);
            const iter2 = evalSingleElement(el, iter1);
            const loopStates = isGuaranteedNonEmptyFor(vFor)
              ? new Set([...iter1, ...iter2])
              : new Set([...inStates, ...iter1, ...iter2]);
            return visibility === "conditionally-hidden"
              ? new Set([...inStates, ...loopStates])
              : loopStates;
          }

          const rendered = evalSingleElement(el, inStates);
          if (visibility === "conditionally-hidden") {
            return new Set([...inStates, ...rendered]);
          }
          return rendered;
        }

        function evalChildren(children, inStates, optionalNamedSlots = false) {
          let states = new Set(inStates);
          let i = 0;
          while (i < children.length) {
            const child = children[i];
            if (!child || child.type !== "VElement") {
              i += 1;
              continue;
            }

            if (getDirective(child, "if")) {
              const chain = [child];
              let j = i + 1;
              while (j < children.length) {
                const next = children[j];
                if (!next || (next.type === "VText" && !next.value.trim())) {
                  j += 1;
                  continue;
                }
                if (
                  next.type === "VElement" &&
                  (getDirective(next, "else-if") || getDirective(next, "else"))
                ) {
                  chain.push(next);
                  const isElse = Boolean(getDirective(next, "else"));
                  j += 1;
                  if (isElse) break;
                  continue;
                }
                break;
              }

              const hasElse = Boolean(
                getDirective(chain[chain.length - 1], "else")
              );
              const branchUnion = new Set(hasElse ? [] : states);
              for (const branchEl of chain) {
                const branchOut = evalElement(branchEl, states);
                for (const s of branchOut) branchUnion.add(s);
              }
              states = branchUnion;
              i = j;
              continue;
            }

            if (getDirective(child, "else-if") || getDirective(child, "else")) {
              const orphanOut = evalElement(child, states);
              states = new Set([...states, ...orphanOut]);
              i += 1;
              continue;
            }

            const slotName = getSlotName(child);
            if (
              optionalNamedSlots &&
              slotName &&
              slotName !== "default" &&
              slotName !== "header"
            ) {
              const slotOut = evalElement(child, states);
              states = new Set([...states, ...slotOut]);
              i += 1;
              continue;
            }

            states = evalElement(child, states);
            i += 1;
          }
          return states;
        }

        evalChildren(templateBody.children || [], new Set([null]), false);
      },
    };
  },
};
