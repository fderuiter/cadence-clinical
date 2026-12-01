/**
 * Zero-dependency build-time Mermaid validator and accessible SVG compiler.
 * Supports the seven portal diagram grammars:
 *   flowchart, graph, sequenceDiagram, stateDiagram-v2, classDiagram, gantt, erDiagram
 */

const FLOW_DIRECTIONS = new Set(["TB", "TD", "BT", "RL", "LR"]);

const EDGE_OPERATORS = [
  "<-->",
  "<-.->",
  "<==>",
  "-.->",
  "-.-",
  "-->",
  "---",
  "==>",
  "===",
  "--x",
  "--o",
];

function fnv1aHex(input) {
  let hash = 0x811c9dc5;
  for (let i = 0; i < input.length; i += 1) {
    hash ^= input.charCodeAt(i);
    hash = Math.imul(hash, 0x01000193);
  }
  return (hash >>> 0).toString(16).padStart(8, "0");
}

function escapeXml(text) {
  return String(text ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#39;");
}

const MIN_PRINTABLE_CODE_POINT = 0x20;
const MAX_UNICODE_CODE_POINT = 0x10ffff;

/**
 * Returns true when `code` is a printable, XML-safe, non-emoji Unicode scalar value
 * (`U+0020..U+D7FF` or `U+E000..U+10FFFF`, excluding DEL/C1 controls
 * `U+007F..U+009F`, XML 1.0 noncharacters `U+FFFE..U+FFFF`, and emoji pictographs).
 * @param {number} code
 * @returns {boolean}
 */
function isDecodableEntityCodePoint(code) {
  if (
    !Number.isSafeInteger(code) ||
    code < MIN_PRINTABLE_CODE_POINT ||
    code > MAX_UNICODE_CODE_POINT
  ) {
    return false;
  }
  if (code >= 0x7f && code <= 0x9f) {
    return false;
  }
  if (code >= 0xd800 && code <= 0xdfff) {
    return false;
  }
  if (code === 0xfffe || code === 0xffff) {
    return false;
  }
  return !/\p{Extended_Pictographic}/u.test(String.fromCodePoint(code));
}

/**
 * Decodes Mermaid numeric/named character entities such as `#59;` -> `;`.
 * Out-of-range, surrogate, control, or XML-invalid numeric entities are
 * preserved as literal text so rendering never throws `RangeError` or emits
 * ill-formed XML.
 * @param {string} text
 * @returns {string}
 */
export function decodeMermaidEntities(text) {
  return String(text ?? "")
    .replace(/(?:&#|#)(\d+);/g, (match, dec) => {
      const code = Number.parseInt(dec, 10);
      return isDecodableEntityCodePoint(code)
        ? String.fromCodePoint(code)
        : match;
    })
    .replace(/&#x([0-9a-fA-F]+);/g, (match, hex) => {
      const code = Number.parseInt(hex, 16);
      return isDecodableEntityCodePoint(code)
        ? String.fromCodePoint(code)
        : match;
    })
    .replace(/#quot;/gi, '"')
    .replace(/#amp;/gi, "&")
    .replace(/#lt;/gi, "<")
    .replace(/#gt;/gi, ">")
    .replace(/#colon;/gi, ":")
    .replace(/#semi;/gi, ";")
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'");
}

function splitLabelLines(rawLabel, maxChars = 40) {
  const normalized = decodeMermaidEntities(
    String(rawLabel ?? "")
      .replace(/<br\s*\/?>/gi, "\n")
      .replace(/\\n/g, "\n")
  );
  const rawLines = normalized.split("\n").map((line) => line.trim());
  const lines = [];
  for (const rawLine of rawLines) {
    if (!rawLine) continue;
    if (rawLine.length <= maxChars || !rawLine.includes(" ")) {
      lines.push(rawLine);
      continue;
    }
    const words = rawLine.split(/\s+/);
    let current = "";
    for (const word of words) {
      if (!current) {
        current = word;
      } else if (current.length + 1 + word.length <= maxChars) {
        current += ` ${word}`;
      } else {
        lines.push(current);
        current = word;
      }
    }
    if (current) {
      lines.push(current);
    }
  }
  return lines.length > 0 ? lines : [""];
}

function measureTextWidth(text, fontSize = 13, isMono = false) {
  const str = String(text ?? "");
  let units = 0;
  for (let i = 0; i < str.length; i += 1) {
    const ch = str[i];
    if (isMono) {
      units += 0.62;
    } else if ("ilI1|.,:;!'` ".includes(ch)) {
      units += 0.34;
    } else if ("mwMW@%&QGO".includes(ch)) {
      units += 0.84;
    } else if (ch >= "A" && ch <= "Z") {
      units += 0.68;
    } else {
      units += 0.56;
    }
  }
  return Math.ceil(units * fontSize);
}

function classifyStyleVariant(styleProps) {
  const combined =
    `${styleProps.fill ?? ""} ${styleProps.stroke ?? ""}`.toLowerCase();
  if (
    /#f[0-9a-f]{2}\b|#ff|#fe[0-9a-f]{4}|#dc2626|#ef4444|#b91c1c|\bred\b|\berror\b/.test(
      combined
    )
  ) {
    if (
      /#ff[ef9c]|#fef|#fde|#fcd|#eab|#f59|\bwarn|\byellow|\bamber/.test(
        combined
      )
    ) {
      return "warning";
    }
    return "error";
  }
  if (
    /#df|#d[0-9a-f]f|#dcf|#ecfdf|#15803d|#22c55e|#6b6|\bgreen\b|\bsuccess\b/.test(
      combined
    )
  ) {
    return "success";
  }
  if (
    /#eef|#e0e7ff|#c7d2fe|#99b|#6366f1|#4338ca|\bindigo\b|\bpurple\b/.test(
      combined
    )
  ) {
    return "indigo";
  }
  if (
    /#fffbeb|#fef3c7|#fcd34d|#b45309|\bwarn|\bamber|\byellow/.test(combined)
  ) {
    return "warning";
  }
  if (
    /#e0f2fe|#dbeafe|#eff6ff|#026597|#2563eb|\bblue\b|\bcyan\b/.test(combined)
  ) {
    return "accent";
  }
  return "muted";
}

function getNonCommentLines(source) {
  const rawLines = String(source ?? "").split(/\r?\n/);
  const result = [];
  for (let i = 0; i < rawLines.length; i += 1) {
    const trimmed = rawLines[i].trim();
    if (!trimmed || trimmed.startsWith("%%")) continue;
    result.push({ lineNo: i + 1, text: trimmed, raw: rawLines[i] });
  }
  return result;
}

function stripInlineComment(line) {
  let inQuote = false;
  for (let i = 0; i < line.length - 1; i += 1) {
    const ch = line[i];
    if (ch === '"' && line[i - 1] !== "\\") {
      inQuote = !inQuote;
    } else if (!inQuote && ch === "%" && line[i + 1] === "%") {
      return line.slice(0, i).trim();
    }
  }
  return line.trim();
}

/* ============================================================================
 * 1. FLOWCHART & GRAPH PARSER
 * ========================================================================== */

function parseNodeSpec(rawSpec, lineNo) {
  const spec = rawSpec.trim().replace(/;$/, "").trim();
  if (!spec) {
    throw new Error(`Parse error on line ${lineNo}: Empty node token`);
  }

  const idMatch = spec.match(/^([A-Za-z0-9_][A-Za-z0-9_.-]*)(.*)$/s);
  if (!idMatch) {
    throw new Error(
      `Parse error on line ${lineNo}: Invalid node identifier in '${spec}'`
    );
  }

  const id = idMatch[1];
  const rest = idMatch[2].trim();
  if (!rest) {
    return { id, label: null, shape: null };
  }

  const shapePatterns = [
    { open: "[(", close: ")]", shape: "cylinder" },
    { open: "([", close: "])", shape: "stadium" },
    { open: "((", close: "))", shape: "circle" },
    { open: "{{", close: "}}", shape: "hexagon" },
    { open: "[", close: "]", shape: "rect" },
    { open: "(", close: ")", shape: "round" },
    { open: "{", close: "}", shape: "diamond" },
  ];

  for (const pat of shapePatterns) {
    if (rest.startsWith(pat.open)) {
      if (
        !rest.endsWith(pat.close) ||
        rest.length < pat.open.length + pat.close.length
      ) {
        throw new Error(
          `Parse error on line ${lineNo}: Unclosed node shape '${pat.open}...${pat.close}' in '${spec}'`
        );
      }
      let inner = rest
        .slice(pat.open.length, rest.length - pat.close.length)
        .trim();
      if (inner.startsWith('"')) {
        if (!inner.endsWith('"') || inner.length < 2) {
          throw new Error(
            `Parse error on line ${lineNo}: Unclosed quote in node '${spec}'`
          );
        }
        inner = inner.slice(1, -1);
      } else if (inner.includes('"')) {
        throw new Error(
          `Parse error on line ${lineNo}: Unexpected quote in unquoted node label '${spec}'`
        );
      }
      return { id, label: inner, shape: pat.shape };
    }
  }

  throw new Error(
    `Parse error on line ${lineNo}: Unexpected trailing syntax '${rest}' in node '${spec}'`
  );
}

function splitAmpersandGroup(groupText, lineNo) {
  const parts = [];
  let current = "";
  let inQuote = false;
  let squareDepth = 0;
  let parenDepth = 0;
  let braceDepth = 0;

  for (let i = 0; i < groupText.length; i += 1) {
    const ch = groupText[i];
    if (ch === '"' && groupText[i - 1] !== "\\") {
      inQuote = !inQuote;
      current += ch;
      continue;
    }
    if (!inQuote) {
      if (ch === "[") squareDepth += 1;
      else if (ch === "]") squareDepth -= 1;
      else if (ch === "(") parenDepth += 1;
      else if (ch === ")") parenDepth -= 1;
      else if (ch === "{") braceDepth += 1;
      else if (ch === "}") braceDepth -= 1;

      if (squareDepth < 0 || parenDepth < 0 || braceDepth < 0) {
        throw new Error(
          `Parse error on line ${lineNo}: Unbalanced brackets in '${groupText}'`
        );
      }

      if (
        ch === "&" &&
        squareDepth === 0 &&
        parenDepth === 0 &&
        braceDepth === 0
      ) {
        if (!current.trim()) {
          throw new Error(
            `Parse error on line ${lineNo}: Empty operand around '&' in '${groupText}'`
          );
        }
        parts.push(current.trim());
        current = "";
        continue;
      }
    }
    current += ch;
  }

  if (inQuote || squareDepth !== 0 || parenDepth !== 0 || braceDepth !== 0) {
    throw new Error(
      `Parse error on line ${lineNo}: Unclosed quote or bracket in '${groupText}'`
    );
  }
  if (!current.trim()) {
    throw new Error(
      `Parse error on line ${lineNo}: Missing node operand in '${groupText}'`
    );
  }
  parts.push(current.trim());
  return parts.map((item) => parseNodeSpec(item, lineNo));
}

function tokenizeFlowStatement(statement, lineNo) {
  const groups = [];
  const edges = [];
  let buf = "";
  let inQuote = false;
  let squareDepth = 0;
  let parenDepth = 0;
  let braceDepth = 0;
  let i = 0;

  while (i < statement.length) {
    const ch = statement[i];
    if (ch === '"' && statement[i - 1] !== "\\") {
      inQuote = !inQuote;
      buf += ch;
      i += 1;
      continue;
    }

    if (!inQuote) {
      if (ch === "[") squareDepth += 1;
      else if (ch === "]") squareDepth -= 1;
      else if (ch === "(") parenDepth += 1;
      else if (ch === ")") parenDepth -= 1;
      else if (ch === "{") braceDepth += 1;
      else if (ch === "}") braceDepth -= 1;

      if (squareDepth < 0 || parenDepth < 0 || braceDepth < 0) {
        throw new Error(
          `Parse error on line ${lineNo}: Unbalanced brackets in '${statement}'`
        );
      }

      if (squareDepth === 0 && parenDepth === 0 && braceDepth === 0) {
        let matchedOp = null;
        for (const op of EDGE_OPERATORS) {
          if (statement.startsWith(op, i)) {
            matchedOp = op;
            break;
          }
        }

        if (matchedOp) {
          if (!buf.trim()) {
            throw new Error(
              `Parse error on line ${lineNo}: Missing source node before '${matchedOp}'`
            );
          }
          groups.push(buf.trim());
          buf = "";
          i += matchedOp.length;

          while (i < statement.length && /\s/.test(statement[i])) {
            i += 1;
          }

          let label = "";
          if (statement[i] === "|") {
            i += 1;
            let rawPipe = "";
            let pipeInQuote = false;
            let closedPipe = false;
            while (i < statement.length) {
              const pch = statement[i];
              if (pch === '"' && statement[i - 1] !== "\\") {
                pipeInQuote = !pipeInQuote;
                rawPipe += pch;
                i += 1;
                continue;
              }
              if (!pipeInQuote && pch === "|") {
                closedPipe = true;
                i += 1;
                break;
              }
              rawPipe += pch;
              i += 1;
            }
            if (!closedPipe || pipeInQuote) {
              throw new Error(
                `Parse error on line ${lineNo}: Unclosed pipe edge label in '${statement}'`
              );
            }
            const trimmedPipe = rawPipe.trim();
            const isQuotedPipe =
              trimmedPipe.length >= 2 &&
              trimmedPipe.startsWith('"') &&
              trimmedPipe.endsWith('"');
            if (!isQuotedPipe && /[{}[\]]/.test(trimmedPipe)) {
              throw new Error(
                `Parse error on line ${lineNo}: Unquoted special bracket in edge label '|${trimmedPipe}|'`
              );
            }
            label = isQuotedPipe ? trimmedPipe.slice(1, -1) : trimmedPipe;
          }

          edges.push({ op: matchedOp, label });
          continue;
        }
      }
    }

    buf += ch;
    i += 1;
  }

  if (inQuote || squareDepth !== 0 || parenDepth !== 0 || braceDepth !== 0) {
    throw new Error(
      `Parse error on line ${lineNo}: Unclosed quote or bracket in '${statement}'`
    );
  }

  if (edges.length > 0 && !buf.trim()) {
    throw new Error(
      `Parse error on line ${lineNo}: Missing target node after '${edges[edges.length - 1].op}'`
    );
  }

  if (buf.trim()) {
    groups.push(buf.trim());
  }

  return {
    nodeGroups: groups.map((g) => splitAmpersandGroup(g, lineNo)),
    edges,
  };
}

function parseSubgraphHeader(rest, lineNo, autoIndex) {
  const trimmed = rest.trim();
  if (!trimmed) {
    throw new Error(
      `Parse error on line ${lineNo}: Empty subgraph declaration`
    );
  }

  const bracketMatch = trimmed.match(
    /^([A-Za-z0-9_][A-Za-z0-9_.-]*)\s*\[\s*(?:"([^"]+)"|([^\]]+))\s*\]$/
  );
  if (bracketMatch) {
    return {
      id: bracketMatch[1],
      title: (bracketMatch[2] ?? bracketMatch[3] ?? bracketMatch[1]).trim(),
      explicitId: true,
    };
  }

  if (trimmed.startsWith('"')) {
    if (!trimmed.endsWith('"') || trimmed.length < 2) {
      throw new Error(
        `Parse error on line ${lineNo}: Unclosed quote in subgraph title '${trimmed}'`
      );
    }
    const title = trimmed.slice(1, -1).trim();
    return {
      id: `__sg_${autoIndex}`,
      title,
      explicitId: false,
    };
  }

  if (/^[A-Za-z0-9_][A-Za-z0-9_.-]*$/.test(trimmed)) {
    return {
      id: trimmed,
      title: trimmed,
      explicitId: true,
    };
  }

  return {
    id: `__sg_${autoIndex}`,
    title: trimmed,
    explicitId: false,
  };
}

function parseStyleProps(rawProps, lineNo) {
  const props = {};
  for (const part of rawProps.split(",")) {
    const trimmed = part.trim();
    if (!trimmed) continue;
    const colonIdx = trimmed.indexOf(":");
    if (colonIdx <= 0 || colonIdx === trimmed.length - 1) {
      throw new Error(
        `Parse error on line ${lineNo}: Invalid style property '${trimmed}'`
      );
    }
    const key = trimmed.slice(0, colonIdx).trim().toLowerCase();
    const val = trimmed.slice(colonIdx + 1).trim();
    props[key] = val;
  }
  if (Object.keys(props).length === 0) {
    throw new Error(`Parse error on line ${lineNo}: Empty style directive`);
  }
  return props;
}

function parseFlowchart(lines, headerMatch) {
  let direction = headerMatch[2] || "TD";
  if (direction === "TB") direction = "TD";

  const nodes = new Map();
  const subgraphs = new Map();
  const rootSubgraphIds = [];
  const edges = [];
  const classDefs = new Map();
  const subgraphStack = [];
  let subgraphSeq = 0;
  let orderCounter = 0;

  function ensureNode(spec) {
    if (subgraphs.has(spec.id) && !spec.label && !spec.shape) {
      return subgraphs.get(spec.id);
    }
    let node = nodes.get(spec.id);
    const currentSg =
      subgraphStack.length > 0 ? subgraphStack[subgraphStack.length - 1] : null;
    if (!node) {
      node = {
        id: spec.id,
        label: spec.label ?? spec.id,
        shape: spec.shape ?? "rect",
        parentSubgraphId: currentSg ? currentSg.id : null,
        variant: "default",
        order: orderCounter++,
      };
      nodes.set(spec.id, node);
      if (currentSg) {
        currentSg.nodeIds.push(spec.id);
      }
    } else {
      if (spec.label !== null && spec.label !== undefined) {
        node.label = spec.label;
      }
      if (spec.shape) {
        node.shape = spec.shape;
      }
      if (!node.parentSubgraphId && currentSg) {
        node.parentSubgraphId = currentSg.id;
        currentSg.nodeIds.push(spec.id);
      }
    }
    return node;
  }

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text).replace(/;$/, "").trim();
    if (!clean) continue;

    if (clean === "end") {
      if (subgraphStack.length === 0) {
        throw new Error(
          `Parse error on line ${lineNo}: Unexpected 'end' without matching 'subgraph'`
        );
      }
      subgraphStack.pop();
      continue;
    }

    if (/^subgraph\b/.test(clean)) {
      const rest = clean.slice("subgraph".length).trim();
      const sgHeader = parseSubgraphHeader(rest, lineNo, ++subgraphSeq);
      const parentSg =
        subgraphStack.length > 0
          ? subgraphStack[subgraphStack.length - 1]
          : null;
      const sg = {
        id: sgHeader.id,
        title: sgHeader.title,
        explicitId: sgHeader.explicitId,
        direction: null,
        parentId: parentSg ? parentSg.id : null,
        nodeIds: [],
        childSubgraphIds: [],
        order: orderCounter++,
      };
      subgraphs.set(sg.id, sg);
      if (parentSg) {
        parentSg.childSubgraphIds.push(sg.id);
      } else {
        rootSubgraphIds.push(sg.id);
      }
      subgraphStack.push(sg);
      continue;
    }

    const dirMatch = clean.match(/^direction\s+(\S+)$/);
    if (dirMatch) {
      const nextDir = dirMatch[1].toUpperCase();
      if (!FLOW_DIRECTIONS.has(nextDir)) {
        throw new Error(
          `Parse error on line ${lineNo}: Invalid direction '${dirMatch[1]}'`
        );
      }
      const normalizedDir = nextDir === "TB" ? "TD" : nextDir;
      if (subgraphStack.length > 0) {
        subgraphStack[subgraphStack.length - 1].direction = normalizedDir;
      } else {
        direction = normalizedDir;
      }
      continue;
    }

    const styleMatch = clean.match(/^style\s+([A-Za-z0-9_.,-]+)\s+(.+)$/);
    if (styleMatch) {
      const targetIds = styleMatch[1]
        .split(",")
        .map((s) => s.trim())
        .filter(Boolean);
      const props = parseStyleProps(styleMatch[2], lineNo);
      const variant = classifyStyleVariant(props);
      for (const targetId of targetIds) {
        ensureNode({ id: targetId, label: null, shape: null });
        const targetNode = nodes.get(targetId);
        if (targetNode) {
          targetNode.variant = variant;
        }
      }
      continue;
    }

    const classDefMatch = clean.match(/^classDef\s+([A-Za-z0-9_-]+)\s+(.+)$/);
    if (classDefMatch) {
      const props = parseStyleProps(classDefMatch[2], lineNo);
      classDefs.set(classDefMatch[1], classifyStyleVariant(props));
      continue;
    }

    const classAssignMatch = clean.match(
      /^class\s+([A-Za-z0-9_.,-]+)\s+([A-Za-z0-9_-]+)$/
    );
    if (classAssignMatch) {
      const variant = classDefs.get(classAssignMatch[2]) ?? "accent";
      for (const targetId of classAssignMatch[1]
        .split(",")
        .map((s) => s.trim())) {
        if (nodes.has(targetId)) {
          nodes.get(targetId).variant = variant;
        }
      }
      continue;
    }

    if (/^linkStyle\b/.test(clean)) {
      continue;
    }

    const parsedStmt = tokenizeFlowStatement(clean, lineNo);
    for (const group of parsedStmt.nodeGroups) {
      for (const spec of group) {
        ensureNode(spec);
      }
    }

    for (let eIdx = 0; eIdx < parsedStmt.edges.length; eIdx += 1) {
      const edgeMeta = parsedStmt.edges[eIdx];
      const lhsGroup = parsedStmt.nodeGroups[eIdx];
      const rhsGroup = parsedStmt.nodeGroups[eIdx + 1];
      for (const srcSpec of lhsGroup) {
        for (const dstSpec of rhsGroup) {
          edges.push({
            from: srcSpec.id,
            to: dstSpec.id,
            op: edgeMeta.op,
            label: edgeMeta.label,
          });
        }
      }
    }
  }

  if (subgraphStack.length > 0) {
    throw new Error(
      `Parse error: Unclosed subgraph '${subgraphStack[subgraphStack.length - 1].title}'`
    );
  }

  return {
    kind: "flowchart",
    direction,
    nodes,
    subgraphs,
    rootSubgraphIds,
    edges,
  };
}

/* ============================================================================
 * 2. SEQUENCE DIAGRAM PARSER
 * ========================================================================== */

function parseSequenceDiagram(lines) {
  const participants = new Map();
  const messages = [];
  let title = "";

  function ensureParticipant(id, label = null) {
    let existing = participants.get(id);
    if (!existing) {
      existing = {
        id,
        label: label ? decodeMermaidEntities(label) : id,
      };
      participants.set(id, existing);
    } else if (label) {
      existing.label = decodeMermaidEntities(label);
    }
    return existing;
  }

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text);
    if (!clean) continue;

    const titleMatch = clean.match(/^title\s*:?\s*(.+)$/i);
    if (titleMatch) {
      title = decodeMermaidEntities(titleMatch[1].trim());
      continue;
    }

    if (/^autonumber\b/i.test(clean)) {
      continue;
    }

    const partMatch = clean.match(
      /^(?:participant|actor)\s+([A-Za-z0-9_.-]+)(?:\s+as\s+(.+))?$/
    );
    if (partMatch) {
      const rawLabel = partMatch[2]?.trim().replace(/^"|"$/g, "") ?? null;
      ensureParticipant(partMatch[1], rawLabel);
      continue;
    }

    const msgMatch = clean.match(
      /^([A-Za-z0-9_][A-Za-z0-9_.-]*?)\s*(-->>|->>|-->|->|--x|-x|--\)|-\))[+-]?\s*([A-Za-z0-9_][A-Za-z0-9_.-]*)\s*:\s*(.*)$/
    );
    if (msgMatch) {
      const [, from, arrow, to, rawMessage] = msgMatch;
      // Reject unescaped raw semicolons in sequenceDiagram message text
      if (/(?<!(?:#|&)[A-Za-z0-9#]+);/.test(rawMessage)) {
        throw new Error(
          `Parse error on line ${lineNo}: Unescaped ';' in sequenceDiagram message '${rawMessage.trim()}'`
        );
      }
      ensureParticipant(from);
      ensureParticipant(to);
      messages.push({
        from,
        to,
        dashed: arrow.startsWith("--"),
        text: decodeMermaidEntities(rawMessage.trim()),
      });
      continue;
    }

    throw new Error(
      `Parse error on line ${lineNo}: Invalid sequenceDiagram statement '${clean}'`
    );
  }

  return {
    kind: "sequence",
    title,
    participants: Array.from(participants.values()),
    messages,
  };
}

/* ============================================================================
 * 3. STATE DIAGRAM PARSER
 * ========================================================================== */

function parseStateDiagram(lines) {
  const states = new Map();
  const transitions = [];
  let direction = "TD";
  let orderCounter = 0;

  function ensureState(id, label = null, pseudoKind = null) {
    let st = states.get(id);
    if (!st) {
      st = {
        id,
        label: label ?? id,
        pseudoKind,
        order: orderCounter++,
      };
      states.set(id, st);
    } else if (label) {
      st.label = label;
    }
    return st;
  }

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text).replace(/;$/, "").trim();
    if (!clean) continue;

    const dirMatch = clean.match(/^direction\s+(TB|TD|BT|RL|LR)$/i);
    if (dirMatch) {
      const d = dirMatch[1].toUpperCase();
      direction = d === "TB" ? "TD" : d;
      continue;
    }

    const aliasMatch = clean.match(
      /^state\s+"([^"]+)"\s+as\s+([A-Za-z0-9_.-]+)$/
    );
    if (aliasMatch) {
      ensureState(aliasMatch[2], decodeMermaidEntities(aliasMatch[1]));
      continue;
    }

    const descMatch = clean.match(/^state\s+([A-Za-z0-9_.-]+)\s*:\s*(.+)$/);
    if (descMatch) {
      ensureState(descMatch[1], decodeMermaidEntities(descMatch[2].trim()));
      continue;
    }

    const transMatch = clean.match(
      /^(\[\*\]|[A-Za-z0-9_.-]+)\s*-->\s*(\[\*\]|[A-Za-z0-9_.-]+)(?:\s*:\s*(.+))?$/
    );
    if (transMatch) {
      let [, rawFrom, rawTo, rawLabel = ""] = transMatch;
      if (rawFrom === "[*]" && rawTo === "[*]") {
        throw new Error(
          `Parse error on line ${lineNo}: Invalid '[*] --> [*]' transition`
        );
      }
      let fromId = rawFrom;
      let toId = rawTo;
      if (rawFrom === "[*]") {
        fromId = "__start__";
        ensureState(fromId, "", "start");
      } else {
        ensureState(fromId);
      }
      if (rawTo === "[*]") {
        toId = "__end__";
        ensureState(toId, "", "end");
      } else {
        ensureState(toId);
      }
      transitions.push({
        from: fromId,
        to: toId,
        label: decodeMermaidEntities(rawLabel.trim()),
      });
      continue;
    }

    if (/^[A-Za-z0-9_.-]+$/.test(clean)) {
      ensureState(clean);
      continue;
    }

    throw new Error(
      `Parse error on line ${lineNo}: Invalid stateDiagram statement '${clean}'`
    );
  }

  return {
    kind: "state",
    direction,
    states,
    transitions,
  };
}

/* ============================================================================
 * 4. CLASS DIAGRAM PARSER
 * ========================================================================== */

function parseClassDiagram(lines) {
  const classes = new Map();
  const relations = [];
  let activeClass = null;
  let orderCounter = 0;

  function ensureClass(name) {
    let cls = classes.get(name);
    if (!cls) {
      cls = { name, members: [], order: orderCounter++ };
      classes.set(name, cls);
    }
    return cls;
  }

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text);
    if (!clean) continue;

    if (activeClass) {
      if (clean === "}") {
        activeClass = null;
        continue;
      }
      if (clean.includes("{") || clean.includes("}")) {
        throw new Error(
          `Parse error on line ${lineNo}: Unexpected brace inside class '${activeClass.name}'`
        );
      }
      activeClass.members.push(decodeMermaidEntities(clean));
      continue;
    }

    const openBlockMatch = clean.match(/^class\s+([A-Za-z0-9_]+)\s*\{\s*$/);
    if (openBlockMatch) {
      activeClass = ensureClass(openBlockMatch[1]);
      continue;
    }

    const emptyBlockMatch = clean.match(
      /^class\s+([A-Za-z0-9_]+)\s*\{\s*\}\s*$/
    );
    if (emptyBlockMatch) {
      ensureClass(emptyBlockMatch[1]);
      continue;
    }

    const singleClassMatch = clean.match(/^class\s+([A-Za-z0-9_]+)\s*$/);
    if (singleClassMatch) {
      ensureClass(singleClassMatch[1]);
      continue;
    }

    const memberLineMatch = clean.match(/^([A-Za-z0-9_]+)\s*:\s*(.+)$/);
    const relMatch = clean.match(
      /^([A-Za-z0-9_]+)(?:\s+"([^"]+)")?\s*(<\|--|\*--|o--|-->|--\|>|--\*|--o|<--|--|\.\.>|\.\.\|>|<\.\.)\s*(?:"([^"]+)"\s+)?([A-Za-z0-9_]+)(?:\s*:\s*(.+))?$/
    );
    if (relMatch) {
      const [, from, fromCard = "", arrow, toCard = "", to, label = ""] =
        relMatch;
      ensureClass(from);
      ensureClass(to);
      relations.push({
        from,
        to,
        fromCard: decodeMermaidEntities(fromCard.trim()),
        toCard: decodeMermaidEntities(toCard.trim()),
        arrow,
        label: decodeMermaidEntities(label.trim()),
      });
      continue;
    }

    if (memberLineMatch && !clean.includes("--") && !clean.includes("..")) {
      const cls = ensureClass(memberLineMatch[1]);
      cls.members.push(decodeMermaidEntities(memberLineMatch[2].trim()));
      continue;
    }

    throw new Error(
      `Parse error on line ${lineNo}: Invalid classDiagram statement '${clean}'`
    );
  }

  if (activeClass) {
    throw new Error(`Parse error: Unclosed class block '${activeClass.name}'`);
  }

  return {
    kind: "class",
    classes,
    relations,
  };
}

/* ============================================================================
 * 5. GANTT DIAGRAM PARSER
 * ========================================================================== */

function parseIsoDateUtc(str, lineNo) {
  const m = str.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (!m) {
    throw new Error(
      `Parse error on line ${lineNo}: Expected YYYY-MM-DD date, got '${str}'`
    );
  }
  const year = Number(m[1]);
  const month = Number(m[2]);
  const day = Number(m[3]);
  const ms = Date.UTC(year, month - 1, day);
  if (Number.isNaN(ms) || month < 1 || month > 12 || day < 1 || day > 31) {
    throw new Error(`Parse error on line ${lineNo}: Invalid date '${str}'`);
  }
  return ms;
}

function parseGantt(lines) {
  let title = "";
  let dateFormat = "YYYY-MM-DD";
  let currentSection = "Schedule";
  const tasks = [];
  const tasksById = new Map();
  const DAY_MS = 86_400_000;

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text);
    if (!clean) continue;

    const titleMatch = clean.match(/^title\s+(.+)$/i);
    if (titleMatch) {
      title = decodeMermaidEntities(titleMatch[1].trim());
      continue;
    }

    const dfMatch = clean.match(/^dateFormat\s+(\S+)$/i);
    if (dfMatch) {
      dateFormat = dfMatch[1];
      continue;
    }

    if (
      /^(?:axisFormat|excludes|todayMarker|tickInterval|weekday)\s+/i.test(
        clean
      )
    ) {
      continue;
    }

    const sectionMatch = clean.match(/^section\s+(.+)$/i);
    if (sectionMatch) {
      currentSection = decodeMermaidEntities(sectionMatch[1].trim());
      continue;
    }

    const colonIdx = clean.lastIndexOf(":");
    if (colonIdx <= 0 || colonIdx === clean.length - 1) {
      throw new Error(
        `Parse error on line ${lineNo}: Invalid gantt task line '${clean}'`
      );
    }

    const taskLabel = decodeMermaidEntities(clean.slice(0, colonIdx).trim());
    const metaTokens = clean
      .slice(colonIdx + 1)
      .split(",")
      .map((t) => t.trim())
      .filter(Boolean);

    const statusTags = new Set();
    const positional = [];
    for (const tok of metaTokens) {
      const lower = tok.toLowerCase();
      if (
        lower === "active" ||
        lower === "done" ||
        lower === "crit" ||
        lower === "milestone"
      ) {
        statusTags.add(lower);
      } else {
        positional.push(tok);
      }
    }

    let taskId = `task_${tasks.length + 1}`;
    let startSpec;
    let endOrDurSpec;

    if (positional.length === 3) {
      [taskId, startSpec, endOrDurSpec] = positional;
    } else if (positional.length === 2) {
      [startSpec, endOrDurSpec] = positional;
    } else {
      throw new Error(
        `Parse error on line ${lineNo}: Expected start date and duration in gantt task '${taskLabel}'`
      );
    }

    let startMs;
    const afterMatch = startSpec.match(/^after\s+(\S+)$/i);
    if (afterMatch) {
      const dep = tasksById.get(afterMatch[1]);
      if (!dep) {
        throw new Error(
          `Parse error on line ${lineNo}: Unknown gantt dependency '${afterMatch[1]}'`
        );
      }
      startMs = dep.endMs;
    } else {
      startMs = parseIsoDateUtc(startSpec, lineNo);
    }

    let endMs;
    let durationDays;
    const durMatch = endOrDurSpec.match(/^(\d+)\s*([dwmh])$/i);
    if (durMatch) {
      const amount = Number(durMatch[1]);
      const unit = durMatch[2].toLowerCase();
      durationDays =
        unit === "w"
          ? amount * 7
          : unit === "h"
            ? Math.max(1, Math.ceil(amount / 24))
            : amount;
      endMs = startMs + Math.max(1, durationDays) * DAY_MS;
    } else {
      endMs = parseIsoDateUtc(endOrDurSpec, lineNo);
      durationDays = Math.max(1, Math.round((endMs - startMs) / DAY_MS));
    }

    const task = {
      id: taskId,
      label: taskLabel,
      section: currentSection,
      active: statusTags.has("active"),
      crit: statusTags.has("crit"),
      done: statusTags.has("done"),
      startMs,
      endMs,
      durationDays,
    };
    tasks.push(task);
    tasksById.set(taskId, task);
  }

  void dateFormat;

  if (tasks.length === 0) {
    throw new Error("Parse error: Gantt diagram contains zero tasks");
  }

  return {
    kind: "gantt",
    title,
    tasks,
  };
}

/* ============================================================================
 * 6. ER DIAGRAM PARSER
 * ========================================================================== */

function parseErDiagram(lines) {
  const entities = new Map();
  const relations = [];
  let activeEntity = null;
  let orderCounter = 0;

  function ensureEntity(name) {
    let ent = entities.get(name);
    if (!ent) {
      ent = { name, attributes: [], order: orderCounter++ };
      entities.set(name, ent);
    }
    return ent;
  }

  for (let idx = 1; idx < lines.length; idx += 1) {
    const { lineNo, text } = lines[idx];
    const clean = stripInlineComment(text);
    if (!clean) continue;

    if (activeEntity) {
      if (clean === "}") {
        activeEntity = null;
        continue;
      }
      activeEntity.attributes.push(decodeMermaidEntities(clean));
      continue;
    }

    const blockMatch = clean.match(/^([A-Za-z0-9_-]+)\s*\{\s*$/);
    if (blockMatch) {
      activeEntity = ensureEntity(blockMatch[1]);
      continue;
    }

    const relMatch = clean.match(
      /^([A-Za-z0-9_-]+)\s+(\|\||\|o|o\||\}\||\|\{|\}o|o\{)(--|\.\.)(\|\||\|o|o\||\}\||\|\{|\}o|o\{)\s+([A-Za-z0-9_-]+)\s*:\s*(.+)$/
    );
    if (relMatch) {
      const [, from, leftCard, lineStyle, rightCard, to, rawLabel] = relMatch;
      ensureEntity(from);
      ensureEntity(to);
      relations.push({
        from,
        to,
        leftCard,
        rightCard,
        dashed: lineStyle === "..",
        label: decodeMermaidEntities(rawLabel.trim().replace(/^"|"$/g, "")),
      });
      continue;
    }

    throw new Error(
      `Parse error on line ${lineNo}: Invalid erDiagram statement '${clean}'`
    );
  }

  if (activeEntity) {
    throw new Error(
      `Parse error: Unclosed entity block '${activeEntity.name}'`
    );
  }

  return {
    kind: "er",
    entities,
    relations,
  };
}

/* ============================================================================
 * PUBLIC PARSER & VALIDATOR ENTRYPOINT
 * ========================================================================== */

export function parseMermaidDiagram(source) {
  const lines = getNonCommentLines(source);
  if (lines.length === 0) {
    throw new Error("Parse error on line 1: Empty Mermaid diagram");
  }

  const header = stripInlineComment(lines[0].text).replace(/;$/, "").trim();
  const flowMatch = header.match(/^(flowchart|graph)(?:\s+(\S+))?$/);
  if (flowMatch) {
    if (flowMatch[2] && !FLOW_DIRECTIONS.has(flowMatch[2])) {
      throw new Error(
        `Parse error on line ${lines[0].lineNo}: Invalid flowchart direction '${flowMatch[2]}'`
      );
    }
    return parseFlowchart(lines, flowMatch);
  }

  if (header === "sequenceDiagram") {
    return parseSequenceDiagram(lines);
  }

  if (header === "stateDiagram-v2" || header === "stateDiagram") {
    return parseStateDiagram(lines);
  }

  if (header === "classDiagram") {
    return parseClassDiagram(lines);
  }

  if (header === "gantt") {
    return parseGantt(lines);
  }

  if (header === "erDiagram") {
    return parseErDiagram(lines);
  }

  throw new Error(
    `Parse error on line ${lines[0].lineNo}: Unsupported or malformed Mermaid diagram header '${header}'`
  );
}

export function validateMermaidDiagram(source) {
  parseMermaidDiagram(source);
  return true;
}

export const validateMermaidSyntax = validateMermaidDiagram;

/* ============================================================================
 * LAYERED DAG LAYOUT ENGINE (USED BY FLOWCHART, STATE, CLASS, AND ER)
 * ========================================================================== */

function layoutLayeredItems(items, directedEdges, options = {}) {
  const direction = options.direction || "TD";
  const isHorizontal = direction === "LR" || direction === "RL";
  const isReversed = direction === "BT" || direction === "RL";
  const rankGap = options.rankGap ?? (isHorizontal ? 76 : 64);
  const nodeGap = options.nodeGap ?? (isHorizontal ? 28 : 26);
  const maxPerRow = options.maxPerRow ?? (isHorizontal ? 8 : 6);
  const paddingX = options.paddingX ?? 20;
  const paddingY = options.paddingY ?? 20;

  if (items.length === 0) {
    return { width: paddingX * 2, height: paddingY * 2, positions: new Map() };
  }

  const itemById = new Map(items.map((it) => [it.id, it]));
  const orderOf = new Map(items.map((it, idx) => [it.id, it.order ?? idx]));

  // Build acyclic forward edges (breaking cycles by declaration order)
  const outEdges = new Map(items.map((it) => [it.id, []]));
  const inDegree = new Map(items.map((it) => [it.id, 0]));
  const seenPairs = new Set();

  for (const e of directedEdges) {
    if (!itemById.has(e.from) || !itemById.has(e.to) || e.from === e.to) {
      continue;
    }
    const forwardKey = `${e.from}->${e.to}`;
    const reverseKey = `${e.to}->${e.from}`;
    if (seenPairs.has(forwardKey)) continue;
    if (seenPairs.has(reverseKey)) continue;

    // Check reachability from e.to to e.from to avoid cycles
    const visited = new Set([e.to]);
    const queue = [e.to];
    let createsCycle = false;
    while (queue.length > 0) {
      const cur = queue.shift();
      if (cur === e.from) {
        createsCycle = true;
        break;
      }
      for (const nxt of outEdges.get(cur) ?? []) {
        if (!visited.has(nxt)) {
          visited.add(nxt);
          queue.push(nxt);
        }
      }
    }

    if (!createsCycle) {
      seenPairs.add(forwardKey);
      outEdges.get(e.from).push(e.to);
      inDegree.set(e.to, (inDegree.get(e.to) ?? 0) + 1);
    }
  }

  // Longest-path rank assignment via topological order
  const rank = new Map(items.map((it) => [it.id, 0]));
  const ready = items
    .filter((it) => (inDegree.get(it.id) ?? 0) === 0)
    .sort((a, b) => (orderOf.get(a.id) ?? 0) - (orderOf.get(b.id) ?? 0));

  const visitedTopo = new Set();
  while (ready.length > 0) {
    const cur = ready.shift();
    visitedTopo.add(cur.id);
    const curRank = rank.get(cur.id) ?? 0;
    for (const nxtId of outEdges.get(cur.id) ?? []) {
      if ((rank.get(nxtId) ?? 0) < curRank + 1) {
        rank.set(nxtId, curRank + 1);
      }
      const nextDeg = (inDegree.get(nxtId) ?? 1) - 1;
      inDegree.set(nxtId, nextDeg);
      if (nextDeg === 0) {
        ready.push(itemById.get(nxtId));
        ready.sort(
          (a, b) => (orderOf.get(a.id) ?? 0) - (orderOf.get(b.id) ?? 0)
        );
      }
    }
  }

  for (const it of items) {
    if (!visitedTopo.has(it.id)) {
      rank.set(it.id, 0);
    }
  }

  const rawLayers = new Map();
  for (const it of items) {
    const r = rank.get(it.id) ?? 0;
    if (!rawLayers.has(r)) rawLayers.set(r, []);
    rawLayers.get(r).push(it);
  }

  const sortedRanks = Array.from(rawLayers.keys()).sort((a, b) => a - b);
  if (isReversed) {
    sortedRanks.reverse();
  }

  // Barycenter ordering within each rank
  const parentsOf = new Map(items.map((it) => [it.id, []]));
  for (const [src, targets] of outEdges.entries()) {
    for (const dst of targets) {
      parentsOf.get(dst).push(src);
    }
  }

  const slotIndex = new Map();
  const visualRows = [];

  for (const r of sortedRanks) {
    const layerItems = rawLayers.get(r);
    layerItems.sort((a, b) => {
      const pa = parentsOf.get(a.id) ?? [];
      const pb = parentsOf.get(b.id) ?? [];
      const ba =
        pa.length > 0
          ? pa.reduce((acc, id) => acc + (slotIndex.get(id) ?? 0), 0) /
            pa.length
          : null;
      const bb =
        pb.length > 0
          ? pb.reduce((acc, id) => acc + (slotIndex.get(id) ?? 0), 0) /
            pb.length
          : null;
      if (ba !== null && bb !== null && Math.abs(ba - bb) > 0.01) {
        return ba - bb;
      }
      return (orderOf.get(a.id) ?? 0) - (orderOf.get(b.id) ?? 0);
    });

    layerItems.forEach((it, idx) => slotIndex.set(it.id, idx));

    // Split overly wide single ranks into balanced visual sub-rows
    if (layerItems.length > maxPerRow) {
      const subRowCount = Math.ceil(layerItems.length / maxPerRow);
      const chunkSize = Math.ceil(layerItems.length / subRowCount);
      for (let start = 0; start < layerItems.length; start += chunkSize) {
        visualRows.push({
          items: layerItems.slice(start, start + chunkSize),
          isContinuation: start > 0,
        });
      }
    } else {
      visualRows.push({ items: layerItems, isContinuation: false });
    }
  }

  const positions = new Map();

  if (!isHorizontal) {
    const rowMetrics = visualRows.map((row) => {
      const rowWidth =
        row.items.reduce((sum, it) => sum + it.width, 0) +
        Math.max(0, row.items.length - 1) * nodeGap;
      const rowHeight = row.items.reduce(
        (maxH, it) => Math.max(maxH, it.height),
        0
      );
      return { ...row, rowWidth, rowHeight };
    });

    const contentWidth = rowMetrics.reduce(
      (maxW, r) => Math.max(maxW, r.rowWidth),
      0
    );
    let cursorY = paddingY;
    for (let i = 0; i < rowMetrics.length; i += 1) {
      const row = rowMetrics[i];
      if (i > 0) {
        cursorY += row.isContinuation ? Math.round(rankGap * 0.55) : rankGap;
      }
      let cursorX = paddingX + (contentWidth - row.rowWidth) / 2;
      for (const it of row.items) {
        const y = cursorY + (row.rowHeight - it.height) / 2;
        positions.set(it.id, {
          x: Math.round(cursorX),
          y: Math.round(y),
          width: it.width,
          height: it.height,
        });
        cursorX += it.width + nodeGap;
      }
      cursorY += row.rowHeight;
    }

    return {
      width: Math.round(contentWidth + paddingX * 2),
      height: Math.round(cursorY + paddingY),
      positions,
    };
  }

  // Horizontal (LR / RL): each visual row is a vertical column
  const colMetrics = visualRows.map((col) => {
    const colHeight =
      col.items.reduce((sum, it) => sum + it.height, 0) +
      Math.max(0, col.items.length - 1) * nodeGap;
    const colWidth = col.items.reduce(
      (maxW, it) => Math.max(maxW, it.width),
      0
    );
    return { ...col, colWidth, colHeight };
  });

  const contentHeight = colMetrics.reduce(
    (maxH, c) => Math.max(maxH, c.colHeight),
    0
  );
  let cursorX = paddingX;
  for (let i = 0; i < colMetrics.length; i += 1) {
    const col = colMetrics[i];
    if (i > 0) {
      cursorX += col.isContinuation ? Math.round(rankGap * 0.6) : rankGap;
    }
    let cursorY = paddingY + (contentHeight - col.colHeight) / 2;
    for (const it of col.items) {
      const x = cursorX + (col.colWidth - it.width) / 2;
      positions.set(it.id, {
        x: Math.round(x),
        y: Math.round(cursorY),
        width: it.width,
        height: it.height,
      });
      cursorY += it.height + nodeGap;
    }
    cursorX += col.colWidth;
  }

  return {
    width: Math.round(cursorX + paddingX),
    height: Math.round(contentHeight + paddingY * 2),
    positions,
  };
}

/* ============================================================================
 * SVG GEOMETRY & ROUTING HELPERS
 * ========================================================================== */

function rectBorderPoint(box, targetX, targetY) {
  const cx = box.x + box.width / 2;
  const cy = box.y + box.height / 2;
  const dx = targetX - cx;
  const dy = targetY - cy;
  if (Math.abs(dx) < 0.001 && Math.abs(dy) < 0.001) {
    return { x: cx, y: box.y + box.height };
  }
  const hw = box.width / 2;
  const hh = box.height / 2;
  const scaleX = Math.abs(dx) > 0.001 ? hw / Math.abs(dx) : Infinity;
  const scaleY = Math.abs(dy) > 0.001 ? hh / Math.abs(dy) : Infinity;
  const scale = Math.min(scaleX, scaleY);
  return {
    x: Number((cx + dx * scale).toFixed(1)),
    y: Number((cy + dy * scale).toFixed(1)),
  };
}

function diamondBorderPoint(box, targetX, targetY) {
  const cx = box.x + box.width / 2;
  const cy = box.y + box.height / 2;
  const dx = targetX - cx;
  const dy = targetY - cy;
  if (Math.abs(dx) < 0.001 && Math.abs(dy) < 0.001) {
    return { x: cx, y: box.y + box.height };
  }
  const hw = box.width / 2;
  const hh = box.height / 2;
  const denom = Math.abs(dx) / hw + Math.abs(dy) / hh;
  const t = denom > 0 ? 1 / denom : 1;
  return {
    x: Number((cx + dx * t).toFixed(1)),
    y: Number((cy + dy * t).toFixed(1)),
  };
}

function circleBorderPoint(box, targetX, targetY) {
  const cx = box.x + box.width / 2;
  const cy = box.y + box.height / 2;
  const r = Math.min(box.width, box.height) / 2;
  const dx = targetX - cx;
  const dy = targetY - cy;
  const dist = Math.hypot(dx, dy) || 1;
  return {
    x: Number((cx + (dx / dist) * r).toFixed(1)),
    y: Number((cy + (dy / dist) * r).toFixed(1)),
  };
}

function shapeBorderPoint(box, shape, targetX, targetY) {
  if (shape === "diamond") return diamondBorderPoint(box, targetX, targetY);
  if (shape === "circle" || shape === "start" || shape === "end") {
    return circleBorderPoint(box, targetX, targetY);
  }
  return rectBorderPoint(box, targetX, targetY);
}

function renderMultilineText(lines, cx, cy, lineHeight = 18, extraAttrs = "") {
  const startOffset = -((lines.length - 1) * lineHeight) / 2;
  const tspans = lines
    .map((line, idx) => {
      const dy = idx === 0 ? startOffset : lineHeight;
      return `<tspan x="${cx}" dy="${idx === 0 ? dy.toFixed(1) : lineHeight}">${escapeXml(line)}</tspan>`;
    })
    .join("");
  return `<text x="${cx}" y="${cy}" text-anchor="middle" dominant-baseline="central"${extraAttrs ? ` ${extraAttrs}` : ""}>${tspans}</text>`;
}

function measureEdgeLabelPill(label, maxChars = 28) {
  const lines = splitLabelLines(label, maxChars);
  const lineHeight = 15;
  const maxW = lines.reduce(
    (m, l) => Math.max(m, measureTextWidth(l, 12, false)),
    0
  );
  return {
    lines,
    lineHeight,
    pillW: maxW + 14,
    pillH: lines.length * lineHeight + 8,
  };
}

function renderEdgeLabelPillAt(measured, x, y) {
  const rx = Math.round(x - measured.pillW / 2);
  const ry = Math.round(y - measured.pillH / 2);
  return [
    `<g class="mermaid-edge-label">`,
    `<rect x="${rx}" y="${ry}" width="${measured.pillW}" height="${measured.pillH}" rx="4" />`,
    renderMultilineText(
      measured.lines,
      Math.round(x),
      Math.round(y),
      measured.lineHeight
    ),
    `</g>`,
  ].join("");
}

function renderEdgeLabelPill(label, x, y) {
  if (!label) return "";
  const measured = measureEdgeLabelPill(label, 34);
  return renderEdgeLabelPillAt(measured, x, y);
}

function boxesOverlap(a, b, pad = 0) {
  return (
    a.x - pad < b.x + b.width &&
    a.x + a.width + pad > b.x &&
    a.y - pad < b.y + b.height &&
    a.y + a.height + pad > b.y
  );
}

function boxOverlapArea(a, b, pad = 0) {
  const ox =
    Math.min(a.x + a.width + pad, b.x + b.width) - Math.max(a.x - pad, b.x);
  const oy =
    Math.min(a.y + a.height + pad, b.y + b.height) - Math.max(a.y - pad, b.y);
  return ox > 0 && oy > 0 ? ox * oy : 0;
}

function expandBoundsWithBox(bounds, box) {
  if (!bounds || !box) return;
  bounds.minX = Math.min(bounds.minX, box.x);
  bounds.minY = Math.min(bounds.minY, box.y);
  bounds.maxX = Math.max(bounds.maxX, box.x + box.width);
  bounds.maxY = Math.max(bounds.maxY, box.y + box.height);
}

function placeCollisionFreeLabelPill(
  label,
  anchors,
  obstacleBoxes,
  placedPills,
  bounds,
  maxChars = 28
) {
  if (!label) return "";
  const measured = measureEdgeLabelPill(label, maxChars);
  const dyOffsets = [0, -16, 16, -32, 32, -48, 48];
  const dxOffsets = [0, -28, 28, -56, 56, -84, 84];

  const candidates = [];
  for (const anchor of anchors) {
    candidates.push({ x: anchor.x, y: anchor.y });
  }
  const primary = anchors[0] ?? { x: 0, y: 0 };
  for (const dy of dyOffsets) {
    for (const dx of dxOffsets) {
      if (dx === 0 && dy === 0) continue;
      candidates.push({ x: primary.x + dx, y: primary.y + dy });
    }
  }

  let chosen = null;
  let bestPenalty = Infinity;

  for (const cand of candidates) {
    const candBox = {
      x: Math.round(cand.x - measured.pillW / 2),
      y: Math.round(cand.y - measured.pillH / 2),
      width: measured.pillW,
      height: measured.pillH,
    };
    let overlapPenalty = 0;
    for (const obs of obstacleBoxes) {
      overlapPenalty += boxOverlapArea(candBox, obs, 4) * 4;
    }
    for (const prev of placedPills) {
      overlapPenalty += boxOverlapArea(candBox, prev, 5) * 6;
    }
    const distPenalty =
      Math.hypot(cand.x - primary.x, cand.y - primary.y) * 0.25;
    const totalPenalty = overlapPenalty + distPenalty;

    if (overlapPenalty === 0) {
      chosen = { x: cand.x, y: cand.y, box: candBox };
      break;
    }
    if (totalPenalty < bestPenalty) {
      bestPenalty = totalPenalty;
      chosen = { x: cand.x, y: cand.y, box: candBox };
    }
  }

  placedPills.push(chosen.box);
  expandBoundsWithBox(bounds, chosen.box);
  return renderEdgeLabelPillAt(measured, chosen.x, chosen.y);
}

function segmentHitsIntermediateNode(p1, p2, fromId, toId, nodeBoxesById) {
  for (const [id, box] of nodeBoxesById.entries()) {
    if (id === fromId || id === toId) continue;
    for (let step = 1; step <= 9; step += 1) {
      const t = step / 10;
      const px = p1.x + (p2.x - p1.x) * t;
      const py = p1.y + (p2.y - p1.y) * t;
      if (
        px >= box.x - 6 &&
        px <= box.x + box.width + 6 &&
        py >= box.y - 6 &&
        py <= box.y + box.height + 6
      ) {
        return true;
      }
    }
  }
  return false;
}

function cubicPoint(p0, p1, p2, p3, t) {
  const mt = 1 - t;
  const x =
    mt * mt * mt * p0.x +
    3 * mt * mt * t * p1.x +
    3 * mt * t * t * p2.x +
    t * t * t * p3.x;
  const y =
    mt * mt * mt * p0.y +
    3 * mt * mt * t * p1.y +
    3 * mt * t * t * p2.y +
    t * t * t * p3.y;
  return { x, y };
}

function renderSvgMarkers(prefix) {
  return [
    `<defs>`,
    `<marker id="${prefix}-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">`,
    `<path d="M 0 1.5 L 9 5 L 0 8.5 z" class="mermaid-marker-fill" />`,
    `</marker>`,
    `<marker id="${prefix}-open-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">`,
    `<path d="M 1 1.5 L 9 5 L 1 8.5" fill="none" stroke-width="1.6" class="mermaid-marker-stroke" />`,
    `</marker>`,
    `</defs>`,
  ].join("");
}

function wrapSvg({ prefix, kind, ariaLabel, width, height, bounds, body }) {
  const minX = bounds ? Math.min(0, Math.floor(bounds.minX - 16)) : 0;
  const minY = bounds ? Math.min(0, Math.floor(bounds.minY - 16)) : 0;
  const maxX = bounds
    ? Math.max(Math.ceil(width), Math.ceil(bounds.maxX + 16))
    : Math.ceil(width);
  const maxY = bounds
    ? Math.max(Math.ceil(height), Math.ceil(bounds.maxY + 16))
    : Math.ceil(height);
  const safeW = Math.max(120, maxX - minX);
  const safeH = Math.max(60, maxY - minY);
  const escapedLabel = escapeXml(ariaLabel);
  return [
    `<svg xmlns="http://www.w3.org/2000/svg" class="mermaid-svg mermaid-svg--${kind}" role="img" aria-label="${escapedLabel}" viewBox="${minX} ${minY} ${safeW} ${safeH}" width="${safeW}" height="${safeH}" style="width: 100%; max-width: ${safeW}px; height: auto;">`,
    `<title>${escapedLabel}</title>`,
    renderSvgMarkers(prefix),
    body,
    `</svg>`,
  ].join("");
}

/* ============================================================================
 * 1. FLOWCHART & GRAPH RENDERER
 * ========================================================================== */

function measureFlowNode(node) {
  const lines = splitLabelLines(node.label, 48);
  const lineHeight = 18;
  const textWidth = lines.reduce(
    (m, l) => Math.max(m, measureTextWidth(l, 13, false)),
    0
  );
  const textHeight = lines.length * lineHeight;

  let width = Math.max(88, textWidth + 28);
  let height = Math.max(40, textHeight + 18);

  if (node.shape === "cylinder") {
    width = Math.max(104, textWidth + 32);
    height = Math.max(52, textHeight + 28);
  } else if (node.shape === "diamond") {
    width = Math.max(124, Math.round(textWidth * 1.55) + 36);
    height = Math.max(68, Math.round(textHeight * 1.65) + 28);
  } else if (node.shape === "circle") {
    const d = Math.max(56, textWidth + 24, textHeight + 24);
    width = d;
    height = d;
  } else if (node.shape === "stadium" || node.shape === "hexagon") {
    width = Math.max(96, textWidth + 36);
  }

  return { lines, width, height };
}

function renderFlowchartSvg(ast, prefix) {
  const nodeMetrics = new Map();
  for (const node of ast.nodes.values()) {
    nodeMetrics.set(node.id, measureFlowNode(node));
  }

  // Map every node / subgraph to its ancestor chain for compound layout
  const ownerAtParent = new Map();
  function findChildInContainer(entityId, parentSgId) {
    let curId = entityId;
    while (curId) {
      const node = ast.nodes.get(curId);
      const sg = ast.subgraphs.get(curId);
      const directParent = node
        ? node.parentSubgraphId
        : sg
          ? sg.parentId
          : null;
      if (directParent === parentSgId) {
        return curId;
      }
      curId = directParent;
    }
    return null;
  }
  void ownerAtParent;

  const sgLocalLayouts = new Map();

  function layoutContainer(sgId) {
    const sg = sgId ? ast.subgraphs.get(sgId) : null;
    const childSgIds = sg ? sg.childSubgraphIds : ast.rootSubgraphIds;
    const childNodeIds = sg
      ? sg.nodeIds
      : Array.from(ast.nodes.values())
          .filter((n) => !n.parentSubgraphId)
          .map((n) => n.id);

    for (const cSgId of childSgIds) {
      layoutContainer(cSgId);
    }

    const items = [];
    for (const cSgId of childSgIds) {
      const cSg = ast.subgraphs.get(cSgId);
      const cLayout = sgLocalLayouts.get(cSgId);
      items.push({
        id: cSgId,
        isSubgraph: true,
        width: cLayout.width,
        height: cLayout.height,
        order: cSg.order,
      });
    }
    for (const nId of childNodeIds) {
      const n = ast.nodes.get(nId);
      const m = nodeMetrics.get(nId);
      items.push({
        id: nId,
        isSubgraph: false,
        width: m.width,
        height: m.height,
        order: n.order,
      });
    }

    // Project edges whose endpoints reside inside different direct children of this container
    const projectedEdges = [];
    for (const edge of ast.edges) {
      if (edge.op === "---" && sg?.direction === "LR") {
        // Horizontal chain inside LR subgraph
        const a = findChildInContainer(edge.from, sgId);
        const b = findChildInContainer(edge.to, sgId);
        if (a && b && a !== b) {
          projectedEdges.push({ from: a, to: b });
        }
        continue;
      }
      const a = findChildInContainer(edge.from, sgId);
      const b = findChildInContainer(edge.to, sgId);
      if (a && b && a !== b) {
        projectedEdges.push({ from: a, to: b });
      }
    }

    const hasLabeledEdges = ast.edges.some((e) => Boolean(e.label));
    const localDir = sg?.direction || ast.direction || "TD";
    const headerHeight = sg ? 34 : 0;
    const padX = sg ? 18 : 22;
    const padBottom = sg ? 18 : 22;
    const baseLayout = layoutLayeredItems(items, projectedEdges, {
      direction: localDir,
      rankGap: sg ? (hasLabeledEdges ? 60 : 48) : hasLabeledEdges ? 84 : 62,
      nodeGap: sg ? (hasLabeledEdges ? 28 : 20) : hasLabeledEdges ? 46 : 24,
      maxPerRow: localDir === "LR" ? 7 : 5,
      paddingX: padX,
      paddingY: padBottom,
    });

    const titleWidth = sg ? measureTextWidth(sg.title, 13, false) + 36 : 0;
    const finalWidth = Math.max(baseLayout.width, titleWidth);
    const xShift = Math.round((finalWidth - baseLayout.width) / 2);
    const yShift = headerHeight;

    const shiftedPositions = new Map();
    for (const [id, box] of baseLayout.positions.entries()) {
      shiftedPositions.set(id, {
        x: box.x + xShift,
        y: box.y + yShift,
        width: box.width,
        height: box.height,
      });
    }

    const result = {
      width: finalWidth,
      height: baseLayout.height + headerHeight,
      positions: shiftedPositions,
    };
    if (sgId) {
      sgLocalLayouts.set(sgId, result);
    }
    return result;
  }

  const rootLayout = layoutContainer(null);

  // Resolve absolute coordinates for all subgraphs and nodes
  const absSubgraphs = new Map();
  const absNodes = new Map();

  function assignAbsolute(sgId, offsetX, offsetY, positionsMap) {
    for (const [id, relBox] of positionsMap.entries()) {
      const absBox = {
        x: offsetX + relBox.x,
        y: offsetY + relBox.y,
        width: relBox.width,
        height: relBox.height,
      };
      if (ast.subgraphs.has(id)) {
        absSubgraphs.set(id, absBox);
        const childLayout = sgLocalLayouts.get(id);
        assignAbsolute(id, absBox.x, absBox.y, childLayout.positions);
      } else {
        absNodes.set(id, absBox);
      }
    }
    void sgId;
  }

  assignAbsolute(null, 0, 0, rootLayout.positions);

  const parts = [];

  // 1. Subgraph containers (outer-to-inner)
  function emitSubgraphBoxes(sgIds, depth = 0) {
    for (const sgId of sgIds) {
      const sg = ast.subgraphs.get(sgId);
      const box = absSubgraphs.get(sgId);
      if (!sg || !box) continue;
      const depthClass = depth % 2 === 1 ? " mermaid-cluster--nested" : "";
      parts.push(
        `<g class="mermaid-cluster${depthClass}">`,
        `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="8" />`,
        `<text x="${box.x + 14}" y="${box.y + 21}" class="mermaid-cluster-title">${escapeXml(decodeMermaidEntities(sg.title))}</text>`,
        `</g>`
      );
      emitSubgraphBoxes(sg.childSubgraphIds, depth + 1);
    }
  }
  emitSubgraphBoxes(ast.rootSubgraphIds, 0);

  // 2. Edges & labels
  const pairSeenCount = new Map();
  const edgeLabelOverlays = [];
  const obstacleBoxes = Array.from(absNodes.values());
  const placedPills = [];
  const bounds = {
    minX: 0,
    minY: 0,
    maxX: rootLayout.width,
    maxY: rootLayout.height,
  };
  let leftBypassIdx = 0;
  let rightBypassIdx = 0;

  for (const edge of ast.edges) {
    const srcBox = absNodes.get(edge.from) ?? absSubgraphs.get(edge.from);
    const dstBox = absNodes.get(edge.to) ?? absSubgraphs.get(edge.to);
    if (!srcBox || !dstBox) continue;

    const srcShape = ast.nodes.get(edge.from)?.shape ?? "rect";
    const dstShape = ast.nodes.get(edge.to)?.shape ?? "rect";

    const pairKey =
      edge.from < edge.to
        ? `${edge.from}::${edge.to}`
        : `${edge.to}::${edge.from}`;
    const pairIdx = pairSeenCount.get(pairKey) ?? 0;
    pairSeenCount.set(pairKey, pairIdx + 1);

    const dashed = edge.op.includes(".");
    const hasEndArrow = edge.op.endsWith(">");
    const hasStartArrow = edge.op.startsWith("<");
    const dashAttr = dashed ? ` stroke-dasharray="5 4"` : "";
    const markerEndAttr = hasEndArrow
      ? ` marker-end="url(#${prefix}-arrow)"`
      : "";
    const markerStartAttr = hasStartArrow
      ? ` marker-start="url(#${prefix}-arrow)"`
      : "";

    if (edge.from === edge.to) {
      const sx = srcBox.x + srcBox.width;
      const sy = srcBox.y + srcBox.height * 0.35;
      const ex = srcBox.x + srcBox.width;
      const ey = srcBox.y + srcBox.height * 0.65;
      const loopW = 34;
      expandBoundsWithBox(bounds, {
        x: sx,
        y: sy - 14,
        width: loopW + 8,
        height: ey - sy + 28,
      });
      parts.push(
        `<path d="M ${sx} ${sy.toFixed(1)} C ${sx + loopW} ${(sy - 14).toFixed(1)}, ${ex + loopW} ${(ey + 14).toFixed(1)}, ${ex} ${ey.toFixed(1)}" class="mermaid-edge"${dashAttr}${markerStartAttr}${markerEndAttr} />`
      );
      if (edge.label) {
        edgeLabelOverlays.push(
          placeCollisionFreeLabelPill(
            edge.label,
            [{ x: sx + loopW + 12, y: (sy + ey) / 2 }],
            obstacleBoxes,
            placedPills,
            bounds
          )
        );
      }
      continue;
    }

    const srcCx = srcBox.x + srcBox.width / 2;
    const srcCy = srcBox.y + srcBox.height / 2;
    const dstCx = dstBox.x + dstBox.width / 2;
    const dstCy = dstBox.y + dstBox.height / 2;

    const p1 = shapeBorderPoint(srcBox, srcShape, dstCx, dstCy);
    const p2 = shapeBorderPoint(dstBox, dstShape, srcCx, srcCy);

    const isVerticalFlow =
      (ast.direction || "TD") === "TD" || (ast.direction || "TD") === "BT";
    const hitsIntermediate =
      isVerticalFlow &&
      pairIdx === 0 &&
      ast.nodes.has(edge.from) &&
      ast.nodes.has(edge.to) &&
      segmentHitsIntermediateNode(p1, p2, edge.from, edge.to, absNodes);

    if (hitsIntermediate) {
      const avgX = (srcCx + dstCx) / 2;
      const side =
        avgX < rootLayout.width / 2 - 12
          ? -1
          : avgX > rootLayout.width / 2 + 12
            ? 1
            : (leftBypassIdx + rightBypassIdx) % 2 === 0
              ? -1
              : 1;
      const laneIdx = side < 0 ? leftBypassIdx++ : rightBypassIdx++;
      const spanMinY = Math.min(srcBox.y, dstBox.y) - 8;
      const spanMaxY =
        Math.max(srcBox.y + srcBox.height, dstBox.y + dstBox.height) + 8;
      let minSpanX = Math.min(srcBox.x, dstBox.x);
      let maxSpanX = Math.max(srcBox.x + srcBox.width, dstBox.x + dstBox.width);
      for (const box of obstacleBoxes) {
        if (box.y + box.height >= spanMinY && box.y <= spanMaxY) {
          minSpanX = Math.min(minSpanX, box.x);
          maxSpanX = Math.max(maxSpanX, box.x + box.width);
        }
      }
      const sx = side < 0 ? srcBox.x : srcBox.x + srcBox.width;
      const ex = side < 0 ? dstBox.x : dstBox.x + dstBox.width;
      const channelX =
        side < 0 ? minSpanX - 38 - laneIdx * 28 : maxSpanX + 38 + laneIdx * 28;
      const c0 = { x: sx, y: srcCy };
      const c1 = { x: channelX, y: srcCy };
      const c2 = { x: channelX, y: dstCy };
      const c3 = { x: ex, y: dstCy };
      expandBoundsWithBox(bounds, {
        x: Math.min(sx, ex, channelX),
        y: Math.min(srcCy, dstCy),
        width: Math.abs(
          Math.max(sx, ex, channelX) - Math.min(sx, ex, channelX)
        ),
        height: Math.abs(dstCy - srcCy),
      });
      parts.push(
        `<path d="M ${c0.x.toFixed(1)} ${c0.y.toFixed(1)} C ${c1.x.toFixed(1)} ${c1.y.toFixed(1)}, ${c2.x.toFixed(1)} ${c2.y.toFixed(1)}, ${c3.x.toFixed(1)} ${c3.y.toFixed(1)}" class="mermaid-edge"${dashAttr}${markerStartAttr}${markerEndAttr} />`
      );
      if (edge.label) {
        edgeLabelOverlays.push(
          placeCollisionFreeLabelPill(
            edge.label,
            [
              cubicPoint(c0, c1, c2, c3, 0.5),
              cubicPoint(c0, c1, c2, c3, 0.35),
              cubicPoint(c0, c1, c2, c3, 0.65),
            ],
            obstacleBoxes,
            placedPills,
            bounds
          )
        );
      }
      continue;
    }

    const dx = p2.x - p1.x;
    const dy = p2.y - p1.y;
    const len = Math.hypot(dx, dy) || 1;
    const curveOffset =
      pairIdx === 0
        ? 0
        : (pairIdx % 2 === 1 ? 1 : -1) * 22 * Math.ceil(pairIdx / 2);
    const nx = (-dy / len) * curveOffset;
    const ny = (dx / len) * curveOffset;

    if (Math.abs(curveOffset) > 0.5) {
      const ctrlX = (p1.x + p2.x) / 2 + nx * 1.6;
      const ctrlY = (p1.y + p2.y) / 2 + ny * 1.6;
      parts.push(
        `<path d="M ${p1.x} ${p1.y} Q ${ctrlX.toFixed(1)} ${ctrlY.toFixed(1)} ${p2.x} ${p2.y}" class="mermaid-edge"${dashAttr}${markerStartAttr}${markerEndAttr} />`
      );
      if (edge.label) {
        edgeLabelOverlays.push(
          placeCollisionFreeLabelPill(
            edge.label,
            [
              {
                x: (p1.x + p2.x) / 2 + nx * 0.85,
                y: (p1.y + p2.y) / 2 + ny * 0.85,
              },
            ],
            obstacleBoxes,
            placedPills,
            bounds
          )
        );
      }
    } else {
      const midX = (p1.x + p2.x) / 2;
      const midY = (p1.y + p2.y) / 2;
      let c1;
      let c2;
      let pathD;
      if (Math.abs(dy) >= Math.abs(dx) * 0.6) {
        c1 = { x: p1.x, y: midY };
        c2 = { x: p2.x, y: midY };
        pathD = `M ${p1.x} ${p1.y} C ${p1.x} ${midY.toFixed(1)}, ${p2.x} ${midY.toFixed(1)}, ${p2.x} ${p2.y}`;
      } else {
        c1 = { x: midX, y: p1.y };
        c2 = { x: midX, y: p2.y };
        pathD = `M ${p1.x} ${p1.y} C ${midX.toFixed(1)} ${p1.y}, ${midX.toFixed(1)} ${p2.y}, ${p2.x} ${p2.y}`;
      }
      parts.push(
        `<path d="${pathD}" class="mermaid-edge"${dashAttr}${markerStartAttr}${markerEndAttr} />`
      );
      if (edge.label) {
        edgeLabelOverlays.push(
          placeCollisionFreeLabelPill(
            edge.label,
            [
              cubicPoint(p1, c1, c2, p2, 0.5),
              cubicPoint(p1, c1, c2, p2, 0.36),
              cubicPoint(p1, c1, c2, p2, 0.64),
            ],
            obstacleBoxes,
            placedPills,
            bounds
          )
        );
      }
    }
  }

  // 3. Nodes
  for (const node of ast.nodes.values()) {
    const box = absNodes.get(node.id);
    const m = nodeMetrics.get(node.id);
    if (!box || !m) continue;

    const variantClass =
      node.variant && node.variant !== "default"
        ? ` mermaid-node--${node.variant}`
        : "";
    const cx = Math.round(box.x + box.width / 2);
    const cy = Math.round(box.y + box.height / 2);

    let shapeMarkup;
    if (node.shape === "cylinder") {
      const ry = 7;
      const x = box.x;
      const y = box.y;
      const w = box.width;
      const h = box.height;
      const rx = w / 2;
      shapeMarkup = [
        `<path d="M ${x} ${y + ry} A ${rx} ${ry} 0 0 1 ${x + w} ${y + ry} L ${x + w} ${y + h - ry} A ${rx} ${ry} 0 0 1 ${x} ${y + h - ry} Z" />`,
        `<ellipse cx="${x + rx}" cy="${y + ry}" rx="${rx}" ry="${ry}" />`,
      ].join("");
    } else if (node.shape === "diamond") {
      const pts = [
        `${cx},${box.y}`,
        `${box.x + box.width},${cy}`,
        `${cx},${box.y + box.height}`,
        `${box.x},${cy}`,
      ].join(" ");
      shapeMarkup = `<polygon points="${pts}" />`;
    } else if (node.shape === "circle") {
      const r = Math.min(box.width, box.height) / 2;
      shapeMarkup = `<circle cx="${cx}" cy="${cy}" r="${r}" />`;
    } else if (node.shape === "stadium") {
      const r = Math.round(box.height / 2);
      shapeMarkup = `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="${r}" />`;
    } else {
      shapeMarkup = `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="6" />`;
    }

    const textY = node.shape === "cylinder" ? cy + 4 : cy;
    parts.push(
      `<g class="mermaid-node${variantClass}">`,
      shapeMarkup,
      renderMultilineText(m.lines, cx, textY, 18),
      `</g>`
    );
  }

  // 4. Edge label pills on top so no node box occludes a label
  parts.push(...edgeLabelOverlays);

  const firstTitles = [
    ...Array.from(ast.subgraphs.values()).map((s) => s.title),
    ...Array.from(ast.nodes.values())
      .slice(0, 3)
      .map((n) => splitLabelLines(n.label, 48)[0]),
  ].filter(Boolean);
  const summary = `Flowchart diagram: ${firstTitles.slice(0, 3).join(", ") || "architecture flow"}`;

  void boxesOverlap;

  return wrapSvg({
    prefix,
    kind: "flowchart",
    ariaLabel: summary,
    width: rootLayout.width,
    height: rootLayout.height,
    bounds,
    body: parts.join(""),
  });
}

/* ============================================================================
 * 2. SEQUENCE DIAGRAM RENDERER
 * ========================================================================== */

function renderSequenceSvg(ast, prefix) {
  const participants =
    ast.participants.length > 0
      ? ast.participants
      : [{ id: "Actor", label: "Actor" }];

  const boxWidths = participants.map((p) =>
    Math.max(120, measureTextWidth(p.label, 13, false) + 28)
  );
  const boxHeight = 40;

  // Compute minimum column spacing from message labels
  const minGaps = new Array(Math.max(0, participants.length - 1)).fill(150);
  const idxById = new Map(participants.map((p, idx) => [p.id, idx]));

  for (const msg of ast.messages) {
    const i = idxById.get(msg.from) ?? 0;
    const j = idxById.get(msg.to) ?? 0;
    if (i === j) continue;
    const lo = Math.min(i, j);
    const hi = Math.max(i, j);
    const span = hi - lo;
    const labelLines = splitLabelLines(msg.text, 48);
    const needed =
      labelLines.reduce(
        (m, l) => Math.max(m, measureTextWidth(l, 12, false)),
        0
      ) + 44;
    const perGap = Math.ceil(needed / span);
    for (let k = lo; k < hi; k += 1) {
      minGaps[k] = Math.max(minGaps[k], perGap);
    }
  }

  const centers = [];
  let cursorX = 24 + boxWidths[0] / 2;
  centers.push(cursorX);
  for (let i = 1; i < participants.length; i += 1) {
    const minFromBoxes = (boxWidths[i - 1] + boxWidths[i]) / 2 + 28;
    cursorX += Math.max(minGaps[i - 1], minFromBoxes);
    centers.push(cursorX);
  }

  // Account for right-side self-message labels on the rightmost participant
  let rightSelfPad = 28;
  for (const msg of ast.messages) {
    if (msg.from === msg.to) {
      const idx = idxById.get(msg.from) ?? 0;
      const lines = splitLabelLines(msg.text, 42);
      const textW = lines.reduce(
        (m, l) => Math.max(m, measureTextWidth(l, 12, false)),
        0
      );
      const rightEdge = centers[idx] + 46 + textW + 24;
      const lastRight =
        centers[centers.length - 1] + boxWidths[boxWidths.length - 1] / 2;
      if (rightEdge > lastRight + rightSelfPad) {
        rightSelfPad = Math.ceil(rightEdge - lastRight);
      }
    }
  }

  const topOffset = ast.title ? 46 : 20;
  const headerBottom = topOffset + boxHeight;
  let cursorY = headerBottom + 28;

  const messageShapes = [];
  for (const msg of ast.messages) {
    const fromIdx = idxById.get(msg.from) ?? 0;
    const toIdx = idxById.get(msg.to) ?? 0;
    const x1 = centers[fromIdx];
    const x2 = centers[toIdx];
    const dashAttr = msg.dashed ? ` stroke-dasharray="5 4"` : "";

    if (fromIdx === toIdx) {
      const lines = splitLabelLines(msg.text, 42);
      const blockH = Math.max(30, lines.length * 16 + 14);
      const yStart = cursorY + 8;
      const yEnd = yStart + 22;
      const loopW = 36;
      messageShapes.push(
        `<path d="M ${x1} ${yStart} L ${x1 + loopW} ${yStart} L ${x1 + loopW} ${yEnd} L ${x1} ${yEnd}" class="mermaid-edge"${dashAttr} marker-end="url(#${prefix}-arrow)" />`
      );
      const textTspans = lines
        .map(
          (line, lIdx) =>
            `<tspan x="${x1 + loopW + 10}" dy="${lIdx === 0 ? 0 : 16}">${escapeXml(line)}</tspan>`
        )
        .join("");
      messageShapes.push(
        `<text x="${x1 + loopW + 10}" y="${yStart + 6}" class="mermaid-seq-msg-text">${textTspans}</text>`
      );
      cursorY += blockH + 22;
    } else {
      const lines = splitLabelLines(msg.text, 48);
      const labelBlockH = lines.length * 15 + 6;
      const arrowY = cursorY + labelBlockH + 4;
      const midX = Math.round((x1 + x2) / 2);
      messageShapes.push(
        renderEdgeLabelPill(msg.text, midX, cursorY + labelBlockH / 2),
        `<line x1="${x1}" y1="${arrowY}" x2="${x2}" y2="${arrowY}" class="mermaid-edge"${dashAttr} marker-end="url(#${prefix}-arrow)" />`
      );
      cursorY = arrowY + 24;
    }
  }

  const footerTop = cursorY + 8;
  const totalHeight = footerTop + boxHeight + 20;
  const totalWidth =
    centers[centers.length - 1] +
    boxWidths[boxWidths.length - 1] / 2 +
    rightSelfPad;

  const parts = [];
  if (ast.title) {
    parts.push(
      `<text x="${Math.round(totalWidth / 2)}" y="24" text-anchor="middle" class="mermaid-diagram-title">${escapeXml(ast.title)}</text>`
    );
  }

  // Lifelines behind everything
  for (let i = 0; i < participants.length; i += 1) {
    parts.push(
      `<line x1="${centers[i]}" y1="${headerBottom}" x2="${centers[i]}" y2="${footerTop}" class="mermaid-lifeline" stroke-dasharray="5 5" />`
    );
  }

  parts.push(...messageShapes);

  // Top & bottom participant boxes
  for (let i = 0; i < participants.length; i += 1) {
    const p = participants[i];
    const w = boxWidths[i];
    const x = Math.round(centers[i] - w / 2);
    for (const y of [topOffset, footerTop]) {
      parts.push(
        `<g class="mermaid-node mermaid-node--actor">`,
        `<rect x="${x}" y="${y}" width="${w}" height="${boxHeight}" rx="6" />`,
        renderMultilineText(
          splitLabelLines(p.label, 28),
          Math.round(centers[i]),
          Math.round(y + boxHeight / 2),
          16
        ),
        `</g>`
      );
    }
  }

  const ariaLabel = `Sequence diagram: ${participants.map((p) => p.label).join(", ")}`;
  return wrapSvg({
    prefix,
    kind: "sequence",
    ariaLabel,
    width: totalWidth,
    height: totalHeight,
    body: parts.join(""),
  });
}

/* ============================================================================
 * 3. STATE DIAGRAM RENDERER
 * ========================================================================== */

function renderStateSvg(ast, prefix) {
  const items = [];
  const stateLines = new Map();

  for (const st of ast.states.values()) {
    if (st.pseudoKind === "start" || st.pseudoKind === "end") {
      items.push({
        id: st.id,
        width: 26,
        height: 26,
        order: st.order,
      });
      continue;
    }
    const lines = splitLabelLines(st.label, 28);
    stateLines.set(st.id, lines);
    const maxW = lines.reduce(
      (m, l) => Math.max(m, measureTextWidth(l, 13, false)),
      0
    );
    items.push({
      id: st.id,
      width: Math.max(108, maxW + 28),
      height: Math.max(40, lines.length * 18 + 18),
      order: st.order,
    });
  }

  const hasLabels = ast.transitions.some((t) => Boolean(t.label));
  const layout = layoutLayeredItems(items, ast.transitions, {
    direction: ast.direction || "TD",
    rankGap: hasLabels ? 86 : 68,
    nodeGap: hasLabels ? 46 : 32,
    maxPerRow: 4,
    paddingX: 28,
    paddingY: 24,
  });

  const parts = [];
  const labelOverlays = [];
  const pairSeen = new Map();
  const obstacleBoxes = Array.from(layout.positions.values());
  const placedPills = [];
  const bounds = {
    minX: 0,
    minY: 0,
    maxX: layout.width,
    maxY: layout.height,
  };
  let leftBypassIdx = 0;
  let rightBypassIdx = 0;

  for (const tr of ast.transitions) {
    const srcBox = layout.positions.get(tr.from);
    const dstBox = layout.positions.get(tr.to);
    if (!srcBox || !dstBox) continue;

    const srcSt = ast.states.get(tr.from);
    const dstSt = ast.states.get(tr.to);
    const srcShape = srcSt?.pseudoKind ?? "rect";
    const dstShape = dstSt?.pseudoKind ?? "rect";

    if (tr.from === tr.to) {
      const sx = srcBox.x + srcBox.width;
      const sy = srcBox.y + srcBox.height * 0.35;
      const ey = srcBox.y + srcBox.height * 0.65;
      expandBoundsWithBox(bounds, {
        x: sx,
        y: sy - 12,
        width: 42,
        height: ey - sy + 24,
      });
      parts.push(
        `<path d="M ${sx} ${sy.toFixed(1)} C ${sx + 34} ${(sy - 12).toFixed(1)}, ${sx + 34} ${(ey + 12).toFixed(1)}, ${sx} ${ey.toFixed(1)}" class="mermaid-edge" marker-end="url(#${prefix}-arrow)" />`
      );
      if (tr.label) {
        labelOverlays.push(
          placeCollisionFreeLabelPill(
            tr.label,
            [{ x: sx + 46, y: (sy + ey) / 2 }],
            obstacleBoxes,
            placedPills,
            bounds
          )
        );
      }
      continue;
    }

    const pairKey =
      tr.from < tr.to ? `${tr.from}::${tr.to}` : `${tr.to}::${tr.from}`;
    const seen = pairSeen.get(pairKey) ?? 0;
    pairSeen.set(pairKey, seen + 1);

    const srcCx = srcBox.x + srcBox.width / 2;
    const srcCy = srcBox.y + srcBox.height / 2;
    const dstCx = dstBox.x + dstBox.width / 2;
    const dstCy = dstBox.y + dstBox.height / 2;

    const p1 = shapeBorderPoint(srcBox, srcShape, dstCx, dstCy);
    const p2 = shapeBorderPoint(dstBox, dstShape, srcCx, srcCy);

    const isVertical =
      (ast.direction || "TD") === "TD" || (ast.direction || "TD") === "BT";
    const hitsIntermediate =
      isVertical &&
      seen === 0 &&
      segmentHitsIntermediateNode(p1, p2, tr.from, tr.to, layout.positions);

    if (hitsIntermediate) {
      const avgX = (srcCx + dstCx) / 2;
      const side =
        avgX < layout.width / 2 - 12
          ? -1
          : avgX > layout.width / 2 + 12
            ? 1
            : (leftBypassIdx + rightBypassIdx) % 2 === 0
              ? -1
              : 1;
      const laneIdx = side < 0 ? leftBypassIdx++ : rightBypassIdx++;
      const spanMinY = Math.min(srcBox.y, dstBox.y) - 8;
      const spanMaxY =
        Math.max(srcBox.y + srcBox.height, dstBox.y + dstBox.height) + 8;
      let minSpanX = Math.min(srcBox.x, dstBox.x);
      let maxSpanX = Math.max(srcBox.x + srcBox.width, dstBox.x + dstBox.width);
      for (const box of obstacleBoxes) {
        if (box.y + box.height >= spanMinY && box.y <= spanMaxY) {
          minSpanX = Math.min(minSpanX, box.x);
          maxSpanX = Math.max(maxSpanX, box.x + box.width);
        }
      }
      const sx =
        srcShape === "start" || srcShape === "end"
          ? srcCx + side * 9
          : side < 0
            ? srcBox.x
            : srcBox.x + srcBox.width;
      const ex =
        dstShape === "start" || dstShape === "end"
          ? dstCx + side * 11
          : side < 0
            ? dstBox.x
            : dstBox.x + dstBox.width;
      const channelX =
        side < 0 ? minSpanX - 42 - laneIdx * 32 : maxSpanX + 42 + laneIdx * 32;
      const c0 = { x: sx, y: srcCy };
      const c1 = { x: channelX, y: srcCy };
      const c2 = { x: channelX, y: dstCy };
      const c3 = { x: ex, y: dstCy };
      expandBoundsWithBox(bounds, {
        x: Math.min(sx, ex, channelX),
        y: Math.min(srcCy, dstCy),
        width: Math.abs(
          Math.max(sx, ex, channelX) - Math.min(sx, ex, channelX)
        ),
        height: Math.abs(dstCy - srcCy),
      });
      parts.push(
        `<path d="M ${c0.x.toFixed(1)} ${c0.y.toFixed(1)} C ${c1.x.toFixed(1)} ${c1.y.toFixed(1)}, ${c2.x.toFixed(1)} ${c2.y.toFixed(1)}, ${c3.x.toFixed(1)} ${c3.y.toFixed(1)}" class="mermaid-edge" marker-end="url(#${prefix}-arrow)" />`
      );
      if (tr.label) {
        labelOverlays.push(
          placeCollisionFreeLabelPill(
            tr.label,
            [
              cubicPoint(c0, c1, c2, c3, 0.5),
              cubicPoint(c0, c1, c2, c3, 0.34),
              cubicPoint(c0, c1, c2, c3, 0.66),
            ],
            obstacleBoxes,
            placedPills,
            bounds,
            24
          )
        );
      }
      continue;
    }

    const dx = p2.x - p1.x;
    const dy = p2.y - p1.y;
    const len = Math.hypot(dx, dy) || 1;
    const curveOffset =
      seen === 0 ? 0 : (seen % 2 === 1 ? 1 : -1) * 24 * Math.ceil(seen / 2);
    const nx = (-dy / len) * curveOffset;
    const ny = (dx / len) * curveOffset;

    if (Math.abs(curveOffset) > 0.5) {
      const ctrlX = (p1.x + p2.x) / 2 + nx * 1.6;
      const ctrlY = (p1.y + p2.y) / 2 + ny * 1.6;
      parts.push(
        `<path d="M ${p1.x} ${p1.y} Q ${ctrlX.toFixed(1)} ${ctrlY.toFixed(1)} ${p2.x} ${p2.y}" class="mermaid-edge" marker-end="url(#${prefix}-arrow)" />`
      );
      if (tr.label) {
        labelOverlays.push(
          placeCollisionFreeLabelPill(
            tr.label,
            [
              {
                x: (p1.x + p2.x) / 2 + nx * 0.85,
                y: (p1.y + p2.y) / 2 + ny * 0.85,
              },
            ],
            obstacleBoxes,
            placedPills,
            bounds,
            24
          )
        );
      }
    } else {
      const midY = (p1.y + p2.y) / 2;
      const c1 = { x: p1.x, y: midY };
      const c2 = { x: p2.x, y: midY };
      parts.push(
        `<path d="M ${p1.x} ${p1.y} C ${p1.x} ${midY.toFixed(1)}, ${p2.x} ${midY.toFixed(1)}, ${p2.x} ${p2.y}" class="mermaid-edge" marker-end="url(#${prefix}-arrow)" />`
      );
      if (tr.label) {
        labelOverlays.push(
          placeCollisionFreeLabelPill(
            tr.label,
            [
              cubicPoint(p1, c1, c2, p2, 0.5),
              cubicPoint(p1, c1, c2, p2, 0.36),
              cubicPoint(p1, c1, c2, p2, 0.64),
            ],
            obstacleBoxes,
            placedPills,
            bounds,
            24
          )
        );
      }
    }
  }

  for (const st of ast.states.values()) {
    const box = layout.positions.get(st.id);
    if (!box) continue;
    const cx = Math.round(box.x + box.width / 2);
    const cy = Math.round(box.y + box.height / 2);

    if (st.pseudoKind === "start") {
      parts.push(
        `<circle cx="${cx}" cy="${cy}" r="9" class="mermaid-state-start" />`
      );
    } else if (st.pseudoKind === "end") {
      parts.push(
        `<g class="mermaid-state-end">`,
        `<circle cx="${cx}" cy="${cy}" r="11" class="mermaid-state-end-outer" />`,
        `<circle cx="${cx}" cy="${cy}" r="6" class="mermaid-state-start" />`,
        `</g>`
      );
    } else {
      parts.push(
        `<g class="mermaid-node mermaid-node--state">`,
        `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="12" />`,
        renderMultilineText(stateLines.get(st.id) ?? [st.label], cx, cy, 18),
        `</g>`
      );
    }
  }

  parts.push(...labelOverlays);

  const stateNames = Array.from(ast.states.values())
    .filter((s) => !s.pseudoKind)
    .slice(0, 4)
    .map((s) => s.label);
  const ariaLabel = `State diagram: ${stateNames.join(", ") || "state lifecycle"}`;

  return wrapSvg({
    prefix,
    kind: "state",
    ariaLabel,
    width: layout.width,
    height: layout.height,
    bounds,
    body: parts.join(""),
  });
}

/* ============================================================================
 * 4. CLASS DIAGRAM RENDERER
 * ========================================================================== */

function renderClassSvg(ast, prefix) {
  const items = [];
  const headerH = 34;
  const memberLineH = 19;

  for (const cls of ast.classes.values()) {
    const titleW = measureTextWidth(cls.name, 14, false) + 32;
    const memberW = cls.members.reduce(
      (m, mem) => Math.max(m, measureTextWidth(mem, 12.5, true) + 28),
      0
    );
    const width = Math.max(164, titleW, memberW);
    const bodyH =
      cls.members.length > 0 ? cls.members.length * memberLineH + 14 : 12;
    const height = headerH + bodyH;
    items.push({ id: cls.name, width, height, order: cls.order });
  }

  let hasSelfRelation = false;
  for (const rel of ast.relations) {
    if (rel.from === rel.to) hasSelfRelation = true;
  }

  const layout = layoutLayeredItems(items, ast.relations, {
    direction: "TD",
    rankGap: 72,
    nodeGap: 36,
    maxPerRow: 4,
    paddingX: 28,
    paddingY: 24,
  });

  let extraRight = hasSelfRelation ? 130 : 0;
  const parts = [];
  const overlays = [];

  for (const rel of ast.relations) {
    const srcBox = layout.positions.get(rel.from);
    const dstBox = layout.positions.get(rel.to);
    if (!srcBox || !dstBox) continue;

    const dashed = rel.arrow.includes(".");
    const dashAttr = dashed ? ` stroke-dasharray="5 4"` : "";

    if (rel.from === rel.to) {
      const sx = srcBox.x + srcBox.width;
      const sy = srcBox.y + Math.min(28, srcBox.height * 0.32);
      const ey = srcBox.y + Math.max(srcBox.height - 22, srcBox.height * 0.68);
      const loopX = sx + 48;
      parts.push(
        `<path d="M ${sx} ${sy.toFixed(1)} L ${loopX} ${sy.toFixed(1)} L ${loopX} ${ey.toFixed(1)} L ${sx} ${ey.toFixed(1)}" class="mermaid-edge"${dashAttr} marker-end="url(#${prefix}-arrow)" />`
      );
      if (rel.fromCard) {
        overlays.push(
          `<text x="${sx + 8}" y="${(sy - 6).toFixed(1)}" class="mermaid-cardinality-text">${escapeXml(rel.fromCard)}</text>`
        );
      }
      if (rel.toCard) {
        overlays.push(
          `<text x="${sx + 8}" y="${(ey + 14).toFixed(1)}" class="mermaid-cardinality-text">${escapeXml(rel.toCard)}</text>`
        );
      }
      if (rel.label) {
        const pillX =
          loopX + Math.ceil(measureTextWidth(rel.label, 12, false) / 2) + 14;
        extraRight = Math.max(
          extraRight,
          pillX +
            Math.ceil(measureTextWidth(rel.label, 12, false) / 2) +
            20 -
            layout.width
        );
        overlays.push(renderEdgeLabelPill(rel.label, pillX, (sy + ey) / 2));
      }
      continue;
    }

    const srcCx = srcBox.x + srcBox.width / 2;
    const srcCy = srcBox.y + srcBox.height / 2;
    const dstCx = dstBox.x + dstBox.width / 2;
    const dstCy = dstBox.y + dstBox.height / 2;

    const p1 = rectBorderPoint(srcBox, dstCx, dstCy);
    const p2 = rectBorderPoint(dstBox, srcCx, srcCy);
    const midX = (p1.x + p2.x) / 2;
    const midY = (p1.y + p2.y) / 2;

    parts.push(
      `<path d="M ${p1.x} ${p1.y} C ${p1.x} ${midY.toFixed(1)}, ${p2.x} ${midY.toFixed(1)}, ${p2.x} ${p2.y}" class="mermaid-edge"${dashAttr} marker-end="url(#${prefix}-arrow)" />`
    );

    if (rel.fromCard) {
      const cx = p1.x + (p2.x >= p1.x ? 12 : -12);
      const cy = p1.y + (p2.y >= p1.y ? 14 : -8);
      overlays.push(
        `<text x="${cx.toFixed(1)}" y="${cy.toFixed(1)}" text-anchor="middle" class="mermaid-cardinality-text">${escapeXml(rel.fromCard)}</text>`
      );
    }
    if (rel.toCard) {
      const cx = p2.x + (p1.x >= p2.x ? 16 : -16);
      const cy = p2.y + (p1.y >= p2.y ? 14 : -10);
      overlays.push(
        `<text x="${cx.toFixed(1)}" y="${cy.toFixed(1)}" text-anchor="middle" class="mermaid-cardinality-text">${escapeXml(rel.toCard)}</text>`
      );
    }
    if (rel.label) {
      overlays.push(renderEdgeLabelPill(rel.label, midX, midY));
    }
  }

  parts.push(...overlays);

  for (const cls of ast.classes.values()) {
    const box = layout.positions.get(cls.name);
    if (!box) continue;
    parts.push(
      `<g class="mermaid-node mermaid-node--class">`,
      `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="6" />`,
      `<line x1="${box.x}" y1="${box.y + headerH}" x2="${box.x + box.width}" y2="${box.y + headerH}" class="mermaid-class-divider" />`,
      `<text x="${Math.round(box.x + box.width / 2)}" y="${box.y + 21}" text-anchor="middle" class="mermaid-class-title">${escapeXml(cls.name)}</text>`
    );
    cls.members.forEach((mem, idx) => {
      parts.push(
        `<text x="${box.x + 12}" y="${box.y + headerH + 19 + idx * memberLineH}" class="mermaid-class-member">${escapeXml(mem)}</text>`
      );
    });
    parts.push(`</g>`);
  }

  const classNames = Array.from(ast.classes.keys()).slice(0, 4);
  const ariaLabel = `Class diagram: ${classNames.join(", ") || "domain model"}`;

  return wrapSvg({
    prefix,
    kind: "class",
    ariaLabel,
    width: layout.width + Math.max(0, extraRight),
    height: layout.height,
    body: parts.join(""),
  });
}

/* ============================================================================
 * 5. GANTT DIAGRAM RENDERER
 * ========================================================================== */

const MONTH_ABBR = [
  "Jan",
  "Feb",
  "Mar",
  "Apr",
  "May",
  "Jun",
  "Jul",
  "Aug",
  "Sep",
  "Oct",
  "Nov",
  "Dec",
];

function renderGanttSvg(ast, prefix) {
  const DAY_MS = 86_400_000;
  let minMs = Infinity;
  let maxMs = -Infinity;
  for (const t of ast.tasks) {
    if (t.startMs < minMs) minMs = t.startMs;
    if (t.endMs > maxMs) maxMs = t.endMs;
  }
  minMs -= 3 * DAY_MS;
  maxMs += 5 * DAY_MS;
  const spanMs = Math.max(DAY_MS, maxMs - minMs);

  const maxTaskLabelW = ast.tasks.reduce(
    (m, t) => Math.max(m, measureTextWidth(t.label, 12.5, false)),
    180
  );
  const labelColW = Math.min(340, maxTaskLabelW + 28);
  const chartW = 580;
  const rightPad = 24;
  const leftPad = 16;
  const totalWidth = leftPad + labelColW + chartW + rightPad;

  const titleH = ast.title ? 40 : 14;
  const axisH = 26;
  const rowH = 30;
  const sectionHeaderH = 26;

  // Group rows in order with section headers
  const rows = [];
  let lastSection = null;
  for (const task of ast.tasks) {
    if (task.section !== lastSection) {
      rows.push({ type: "section", label: task.section });
      lastSection = task.section;
    }
    rows.push({ type: "task", task });
  }

  const bodyTop = titleH + axisH;
  let bodyHeight = 0;
  for (const r of rows) {
    bodyHeight += r.type === "section" ? sectionHeaderH : rowH;
  }
  const totalHeight = bodyTop + bodyHeight + 24;
  const chartX = leftPad + labelColW;

  const parts = [];
  if (ast.title) {
    parts.push(
      `<text x="${Math.round(totalWidth / 2)}" y="25" text-anchor="middle" class="mermaid-diagram-title">${escapeXml(ast.title)}</text>`
    );
  }

  // Monthly vertical gridlines & axis labels
  const startDate = new Date(minMs);
  let tickYear = startDate.getUTCFullYear();
  let tickMonth = startDate.getUTCMonth();
  while (true) {
    const tickMs = Date.UTC(tickYear, tickMonth, 1);
    if (tickMs > maxMs) break;
    if (tickMs >= minMs) {
      const tx = Math.round(chartX + ((tickMs - minMs) / spanMs) * chartW);
      const tickLabel = `${MONTH_ABBR[tickMonth]} ${tickYear}`;
      parts.push(
        `<line x1="${tx}" y1="${bodyTop - 6}" x2="${tx}" y2="${bodyTop + bodyHeight}" class="mermaid-gantt-grid" />`,
        `<text x="${tx}" y="${bodyTop - 11}" text-anchor="middle" class="mermaid-gantt-axis-text">${escapeXml(tickLabel)}</text>`
      );
    }
    tickMonth += 1;
    if (tickMonth >= 12) {
      tickMonth = 0;
      tickYear += 1;
    }
  }

  // Swimlane rows & task bars
  let y = bodyTop;
  let taskRowIdx = 0;
  for (const row of rows) {
    if (row.type === "section") {
      parts.push(
        `<rect x="${leftPad}" y="${y}" width="${labelColW + chartW}" height="${sectionHeaderH}" rx="4" class="mermaid-gantt-section-bg" />`,
        `<text x="${leftPad + 10}" y="${y + 17}" class="mermaid-gantt-section-title">${escapeXml(row.label)}</text>`
      );
      y += sectionHeaderH;
      continue;
    }

    const { task } = row;
    if (taskRowIdx % 2 === 1) {
      parts.push(
        `<rect x="${leftPad}" y="${y}" width="${labelColW + chartW}" height="${rowH}" class="mermaid-gantt-row-alt" />`
      );
    }
    taskRowIdx += 1;

    const barX = Math.round(
      chartX + ((task.startMs - minMs) / spanMs) * chartW
    );
    const barEndX = Math.round(
      chartX + ((task.endMs - minMs) / spanMs) * chartW
    );
    const barW = Math.max(18, barEndX - barX);
    const barY = y + 5;
    const barH = rowH - 10;
    const barClass = task.active
      ? "mermaid-gantt-bar mermaid-gantt-bar--active"
      : "mermaid-gantt-bar";

    parts.push(
      `<text x="${leftPad + 10}" y="${y + 19}" class="mermaid-gantt-task-label">${escapeXml(task.label)}</text>`,
      `<rect x="${barX}" y="${barY}" width="${barW}" height="${barH}" rx="4" class="${barClass}" />`,
      `<text x="${barX + Math.round(barW / 2)}" y="${y + 19}" text-anchor="middle" class="${task.active ? "mermaid-gantt-bar-duration mermaid-gantt-bar-duration--active" : "mermaid-gantt-bar-duration"}">${task.durationDays}d</text>`
    );

    y += rowH;
  }

  const ariaLabel = ast.title
    ? `Gantt chart: ${ast.title}`
    : `Gantt chart with ${ast.tasks.length} tasks`;

  return wrapSvg({
    prefix,
    kind: "gantt",
    ariaLabel,
    width: totalWidth,
    height: totalHeight,
    body: parts.join(""),
  });
}

/* ============================================================================
 * 6. ER DIAGRAM RENDERER
 * ========================================================================== */

function renderErEndpointMarker(point, towardPoint, cardToken) {
  const dx = towardPoint.x - point.x;
  const dy = towardPoint.y - point.y;
  const len = Math.hypot(dx, dy) || 1;
  const ux = dx / len;
  const uy = dy / len;
  const px = -uy;
  const py = ux;

  const shapes = [];
  const hasMany = cardToken.includes("{") || cardToken.includes("}");
  const hasZero = cardToken.includes("o");
  const isDoubleOne = cardToken === "||";

  if (hasMany) {
    const forkX = point.x + ux * 12;
    const forkY = point.y + uy * 12;
    shapes.push(
      `<line x1="${forkX.toFixed(1)}" y1="${forkY.toFixed(1)}" x2="${(point.x + px * 6).toFixed(1)}" y2="${(point.y + py * 6).toFixed(1)}" class="mermaid-er-marker" />`,
      `<line x1="${forkX.toFixed(1)}" y1="${forkY.toFixed(1)}" x2="${(point.x - px * 6).toFixed(1)}" y2="${(point.y - py * 6).toFixed(1)}" class="mermaid-er-marker" />`
    );
  } else {
    const t1x = point.x + ux * 8;
    const t1y = point.y + uy * 8;
    shapes.push(
      `<line x1="${(t1x + px * 6).toFixed(1)}" y1="${(t1y + py * 6).toFixed(1)}" x2="${(t1x - px * 6).toFixed(1)}" y2="${(t1y - py * 6).toFixed(1)}" class="mermaid-er-marker" />`
    );
  }

  if (isDoubleOne) {
    const t2x = point.x + ux * 14;
    const t2y = point.y + uy * 14;
    shapes.push(
      `<line x1="${(t2x + px * 6).toFixed(1)}" y1="${(t2y + py * 6).toFixed(1)}" x2="${(t2x - px * 6).toFixed(1)}" y2="${(t2y - py * 6).toFixed(1)}" class="mermaid-er-marker" />`
    );
  } else if (hasZero) {
    const ox = point.x + ux * 17;
    const oy = point.y + uy * 17;
    shapes.push(
      `<circle cx="${ox.toFixed(1)}" cy="${oy.toFixed(1)}" r="4" class="mermaid-er-zero" />`
    );
  } else if (hasMany) {
    const tx = point.x + ux * 15;
    const ty = point.y + uy * 15;
    shapes.push(
      `<line x1="${(tx + px * 6).toFixed(1)}" y1="${(ty + py * 6).toFixed(1)}" x2="${(tx - px * 6).toFixed(1)}" y2="${(ty - py * 6).toFixed(1)}" class="mermaid-er-marker" />`
    );
  }

  return shapes.join("");
}

function renderErSvg(ast, prefix) {
  const items = [];
  for (const ent of ast.entities.values()) {
    const titleW = measureTextWidth(ent.name, 13, true) + 32;
    const attrW = ent.attributes.reduce(
      (m, a) => Math.max(m, measureTextWidth(a, 12, true) + 28),
      0
    );
    const width = Math.max(156, titleW, attrW);
    const height =
      ent.attributes.length > 0 ? 34 + ent.attributes.length * 18 + 12 : 42;
    items.push({ id: ent.name, width, height, order: ent.order });
  }

  const layout = layoutLayeredItems(items, ast.relations, {
    direction: "TD",
    rankGap: 80,
    nodeGap: 34,
    maxPerRow: 5,
    paddingX: 28,
    paddingY: 24,
  });

  const parts = [];
  const overlays = [];
  const obstacleBoxes = Array.from(layout.positions.values());
  const placedPills = [];
  const bounds = {
    minX: 0,
    minY: 0,
    maxX: layout.width,
    maxY: layout.height,
  };

  for (const rel of ast.relations) {
    const srcBox = layout.positions.get(rel.from);
    const dstBox = layout.positions.get(rel.to);
    if (!srcBox || !dstBox) continue;

    const srcCx = srcBox.x + srcBox.width / 2;
    const srcCy = srcBox.y + srcBox.height / 2;
    const dstCx = dstBox.x + dstBox.width / 2;
    const dstCy = dstBox.y + dstBox.height / 2;

    const p1 = rectBorderPoint(srcBox, dstCx, dstCy);
    const p2 = rectBorderPoint(dstBox, srcCx, srcCy);
    const midX = (p1.x + p2.x) / 2;
    const midY = (p1.y + p2.y) / 2;
    const dashAttr = rel.dashed ? ` stroke-dasharray="5 4"` : "";

    parts.push(
      `<line x1="${p1.x}" y1="${p1.y}" x2="${p2.x}" y2="${p2.y}" class="mermaid-edge"${dashAttr} />`,
      renderErEndpointMarker(p1, p2, rel.leftCard),
      renderErEndpointMarker(p2, p1, rel.rightCard)
    );
    if (rel.label) {
      overlays.push(
        placeCollisionFreeLabelPill(
          rel.label,
          [
            { x: midX, y: midY },
            { x: p1.x + (p2.x - p1.x) * 0.36, y: p1.y + (p2.y - p1.y) * 0.36 },
            { x: p1.x + (p2.x - p1.x) * 0.64, y: p1.y + (p2.y - p1.y) * 0.64 },
          ],
          obstacleBoxes,
          placedPills,
          bounds
        )
      );
    }
  }

  for (const ent of ast.entities.values()) {
    const box = layout.positions.get(ent.name);
    if (!box) continue;
    const cx = Math.round(box.x + box.width / 2);
    if (ent.attributes.length === 0) {
      parts.push(
        `<g class="mermaid-node mermaid-node--er">`,
        `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="6" />`,
        `<text x="${cx}" y="${Math.round(box.y + box.height / 2)}" text-anchor="middle" dominant-baseline="central" class="mermaid-er-title">${escapeXml(ent.name)}</text>`,
        `</g>`
      );
    } else {
      parts.push(
        `<g class="mermaid-node mermaid-node--er">`,
        `<rect x="${box.x}" y="${box.y}" width="${box.width}" height="${box.height}" rx="6" />`,
        `<line x1="${box.x}" y1="${box.y + 34}" x2="${box.x + box.width}" y2="${box.y + 34}" class="mermaid-class-divider" />`,
        `<text x="${cx}" y="${box.y + 21}" text-anchor="middle" class="mermaid-er-title">${escapeXml(ent.name)}</text>`,
        ...ent.attributes.map(
          (attr, idx) =>
            `<text x="${box.x + 12}" y="${box.y + 52 + idx * 18}" class="mermaid-class-member">${escapeXml(attr)}</text>`
        ),
        `</g>`
      );
    }
  }

  parts.push(...overlays);

  const entNames = Array.from(ast.entities.keys()).slice(0, 4);
  const ariaLabel = `Entity relationship diagram: ${entNames.join(", ") || "schema topology"}`;

  return wrapSvg({
    prefix,
    kind: "er",
    ariaLabel,
    width: layout.width,
    height: layout.height,
    bounds,
    body: parts.join(""),
  });
}

/* ============================================================================
 * PUBLIC SVG COMPILER ENTRYPOINT
 * ========================================================================== */

export function compileMermaidToSvg(source, options = {}) {
  const ast = parseMermaidDiagram(source);
  const diagramIndex = options.diagramIndex ?? 0;
  const prefix = `mmd-${fnv1aHex(`${options.sourceId ?? ""}:${diagramIndex}:${source}`)}`;

  switch (ast.kind) {
    case "flowchart":
      return renderFlowchartSvg(ast, prefix);
    case "sequence":
      return renderSequenceSvg(ast, prefix);
    case "state":
      return renderStateSvg(ast, prefix);
    case "class":
      return renderClassSvg(ast, prefix);
    case "gantt":
      return renderGanttSvg(ast, prefix);
    case "er":
      return renderErSvg(ast, prefix);
    default:
      throw new Error(`Unsupported Mermaid AST kind '${ast.kind}'`);
  }
}
