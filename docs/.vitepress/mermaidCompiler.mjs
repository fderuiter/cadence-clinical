/**
 * Internal zero-dependency Mermaid validator and build-time SVG compiler.
 *
 * Supports the seven diagram grammars used across the Cadence Clinical portal:
 *   - flowchart (TD, TB, BT, LR, RL)
 *   - graph (TD, TB, BT, LR, RL)
 *   - sequenceDiagram
 *   - stateDiagram-v2
 *   - classDiagram
 *   - gantt
 *   - erDiagram
 *
 * Emits accessible static `<svg role="img">` markup styled via semantic CSS
 * custom properties mapped to `packages/ui/tokens.css` (zero inline event
 * handlers, zero external URLs, zero raw hex colors, zero emoji glyphs).
 */

const FONT_CHAR_WIDTH = 7.4;
const MONO_CHAR_WIDTH = 7.4;
const EDGE_LABEL_CHAR_WIDTH = 6.7;

/**
 * Escapes XML text/attribute characters.
 * @param {string} value
 * @returns {string}
 */
function escapeXml(value) {
  return String(value)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#39;");
}

const MIN_PRINTABLE_CODE_POINT = 0x20;
const MAX_UNICODE_CODE_POINT = 0x10ffff;

/**
 * Returns true when `code` is a printable, XML-safe Unicode scalar value
 * (`U+0020..U+D7FF` or `U+E000..U+10FFFF`, excluding DEL/C1 controls
 * `U+007F..U+009F` and XML 1.0 noncharacters `U+FFFE..U+FFFF`).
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
  return code !== 0xfffe && code !== 0xffff;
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
  return String(text)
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
    .replace(/#semi;/gi, ";");
}

/**
 * Splits a Mermaid label into cleaned display lines (`<br/>`, `<br>`, `\n`).
 * @param {string} raw
 * @returns {string[]}
 */
function splitLabelLines(raw) {
  const decoded = decodeMermaidEntities(String(raw ?? ""));
  const normalized = decoded
    .replace(/<br\s*\/?>/gi, "\n")
    .replace(/\\n/g, "\n")
    .replace(/\*(\([^*\n]+\))\*/g, "$1");
  const lines = normalized
    .split(/\r?\n/)
    .map((line) => line.replace(/\s+/g, " ").trim())
    .filter((line, idx, arr) => line.length > 0 || arr.length === 1);
  return lines.length > 0 ? lines : [""];
}

/**
 * Estimates pixel width of a single line of text.
 * @param {string} text
 * @param {number} [charWidth]
 * @returns {number}
 */
function measureTextWidth(text, charWidth = FONT_CHAR_WIDTH) {
  let units = 0;
  for (const ch of String(text)) {
    if ("ilI1|.,:;!'` ".includes(ch)) {
      units += 0.52;
    } else if ("()[]{}/\\-".includes(ch)) {
      units += 0.65;
    } else if ("MW@#%&".includes(ch)) {
      units += 1.28;
    } else if (ch >= "A" && ch <= "Z") {
      units += 1.08;
    } else {
      units += 0.96;
    }
  }
  return Math.ceil(units * charWidth);
}

/**
 * Estimates pixel width of a single line of fixed-width monospace text.
 * @param {string} text
 * @param {number} [charWidth]
 * @returns {number}
 */
function measureMonoWidth(text, charWidth = MONO_CHAR_WIDTH) {
  return Math.ceil(String(text).length * charWidth);
}

/**
 * Formats numbers to at most 1 decimal place for compact SVG output.
 * @param {number} n
 * @returns {string}
 */
function fmt(n) {
  const rounded = Math.round(n * 10) / 10;
  return Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(1);
}

/**
 * Strips `%%` comment lines and joins physical lines that are inside an open `"..."` literal.
 * Throws if a double-quoted string is left unclosed at EOF.
 * @param {string} source
 * @returns {Array<{ line: number, text: string }>}
 */
function preprocessLogicalLines(source) {
  const rawLines = String(source ?? "").split(/\r?\n/);
  const logical = [];
  let buffer = "";
  let startLine = 1;
  let inQuotes = false;

  for (let i = 0; i < rawLines.length; i++) {
    const lineNum = i + 1;
    const raw = rawLines[i];
    const trimmed = raw.trim();

    if (!inQuotes) {
      if (!trimmed || trimmed.startsWith("%%")) {
        continue;
      }
      buffer = trimmed;
      startLine = lineNum;
    } else {
      buffer += `\n${trimmed}`;
    }

    for (let c = 0; c < trimmed.length; c++) {
      const ch = trimmed[c];
      if (ch === "\\" && inQuotes) {
        c += 1;
        continue;
      }
      if (ch === '"') {
        inQuotes = !inQuotes;
      }
    }

    if (!inQuotes) {
      logical.push({ line: startLine, text: buffer });
      buffer = "";
    }
  }

  if (inQuotes) {
    throw new Error(`Line ${startLine}: Unclosed double-quoted string literal`);
  }

  return logical;
}

/**
 * Classifies legacy Mermaid `style Node fill:#...,stroke:#...` directives into semantic token variants.
 * @param {string} styleSpec
 * @returns {"error" | "success" | "indigo" | "warning" | "info" | "default"}
 */
function classifyNodeStyleVariant(styleSpec) {
  const lower = String(styleSpec).toLowerCase();
  if (
    lower.includes("#fdd") ||
    lower.includes("#fee") ||
    lower.includes("#f66") ||
    lower.includes("#dc2") ||
    lower.includes("#b91") ||
    lower.includes("error")
  ) {
    return "error";
  }
  if (
    lower.includes("#dfd") ||
    lower.includes("#dcf") ||
    lower.includes("#6b6") ||
    lower.includes("#158") ||
    lower.includes("#22c") ||
    lower.includes("success")
  ) {
    return "success";
  }
  if (
    lower.includes("#eef") ||
    lower.includes("#99b") ||
    lower.includes("#e0e7ff") ||
    lower.includes("#636") ||
    lower.includes("indigo")
  ) {
    return "indigo";
  }
  if (
    lower.includes("#fef") ||
    (lower.includes("#fff") && lower.includes("#f59")) ||
    lower.includes("#eab") ||
    lower.includes("warn")
  ) {
    return "warning";
  }
  if (
    lower.includes("#e0f") ||
    lower.includes("#eff") ||
    lower.includes("#028")
  ) {
    return "info";
  }
  return "default";
}

// ============================================================================
// 1. FLOWCHART & GRAPH PARSER
// ============================================================================

const FLOW_DIRECTIONS = new Set(["TD", "TB", "BT", "LR", "RL"]);
const FLOW_NODE_ID_RE =
  /^[A-Za-z0-9_](?:[A-Za-z0-9_]|-(?!->|\.->|--|\.-)|\.(?!->|\.))*/;

// Ordered longest-first so `<-->` and `<-.->` match before `-->` / `-.->` / `---`.
const FLOW_ARROWS = [
  { token: "<-.->", lineStyle: "dotted", arrowStart: true, arrowEnd: true },
  { token: "<-->", lineStyle: "solid", arrowStart: true, arrowEnd: true },
  { token: "-.->", lineStyle: "dotted", arrowStart: false, arrowEnd: true },
  { token: "==>", lineStyle: "thick", arrowStart: false, arrowEnd: true },
  { token: "-->", lineStyle: "solid", arrowStart: false, arrowEnd: true },
  { token: "-.-", lineStyle: "dotted", arrowStart: false, arrowEnd: false },
  { token: "---", lineStyle: "solid", arrowStart: false, arrowEnd: false },
  { token: "===", lineStyle: "thick", arrowStart: false, arrowEnd: false },
];

/**
 * Parses a single node reference (`ID`, `ID[Label]`, `ID["Label"]`, `ID[(DB)]`, `ID{Cond}`, `ID(Round)`, `ID([Pill])`)
 * from `str` starting at `pos`.
 * @param {string} str
 * @param {number} pos
 * @param {number} lineNum
 */
function parseFlowNodeRef(str, pos, lineNum) {
  let cursor = pos;
  while (cursor < str.length && /\s/.test(str[cursor])) cursor++;

  const rest = str.slice(cursor);
  const idMatch = FLOW_NODE_ID_RE.exec(rest);
  if (!idMatch) {
    throw new Error(
      `Line ${lineNum}: Expected node identifier near '${rest.slice(0, 32)}'`
    );
  }

  const id = idMatch[0];
  if (id === "end" || id === "subgraph") {
    throw new Error(
      `Line ${lineNum}: Reserved keyword '${id}' cannot be used as node identifier`
    );
  }
  cursor += id.length;

  if (cursor >= str.length) {
    return { id, label: null, shape: null, nextPos: cursor };
  }

  const ch = str[cursor];
  if (ch !== "[" && ch !== "{" && ch !== "(") {
    return { id, label: null, shape: null, nextPos: cursor };
  }

  let openToken = ch;
  let closeToken = ch === "[" ? "]" : ch === "{" ? "}" : ")";
  let shape = ch === "[" ? "rect" : ch === "{" ? "diamond" : "round";

  if (str.slice(cursor, cursor + 2) === "[(") {
    openToken = "[(";
    closeToken = ")]";
    shape = "cylinder";
  } else if (str.slice(cursor, cursor + 2) === "([") {
    openToken = "([";
    closeToken = "])";
    shape = "stadium";
  } else if (str.slice(cursor, cursor + 2) === "[[") {
    openToken = "[[";
    closeToken = "]]";
    shape = "subroutine";
  } else if (str.slice(cursor, cursor + 2) === "{{") {
    openToken = "{{";
    closeToken = "}}";
    shape = "hexagon";
  } else if (str.slice(cursor, cursor + 2) === "((") {
    openToken = "((";
    closeToken = "))";
    shape = "circle";
  }

  cursor += openToken.length;
  const contentStart = cursor;
  let inQuotes = false;
  let foundClose = -1;

  while (cursor < str.length) {
    const c = str[cursor];
    if (c === "\\" && inQuotes) {
      cursor += 2;
      continue;
    }
    if (c === '"') {
      inQuotes = !inQuotes;
      cursor += 1;
      continue;
    }
    if (
      !inQuotes &&
      str.slice(cursor, cursor + closeToken.length) === closeToken
    ) {
      foundClose = cursor;
      break;
    }
    cursor += 1;
  }

  if (foundClose < 0) {
    throw new Error(
      `Line ${lineNum}: Unclosed node shape '${openToken}...${closeToken}' for node '${id}'`
    );
  }

  let rawLabel = str.slice(contentStart, foundClose).trim();
  if (
    rawLabel.startsWith('"') &&
    rawLabel.endsWith('"') &&
    rawLabel.length >= 2
  ) {
    rawLabel = rawLabel.slice(1, -1);
  } else if (/[[\]{}]/.test(rawLabel)) {
    throw new Error(
      `Line ${lineNum}: Unquoted special bracket/brace in label for node '${id}' (wrap label in double quotes)`
    );
  }

  return {
    id,
    label: rawLabel,
    shape,
    nextPos: foundClose + closeToken.length,
  };
}

/**
 * Parses an `&`-separated group of node references (`A & B & C`).
 */
function parseFlowNodeGroup(str, pos, lineNum) {
  const nodes = [];
  let cursor = pos;

  while (true) {
    const nodeRef = parseFlowNodeRef(str, cursor, lineNum);
    nodes.push(nodeRef);
    cursor = nodeRef.nextPos;
    while (cursor < str.length && /\s/.test(str[cursor])) cursor++;
    if (str[cursor] === "&") {
      cursor += 1;
      continue;
    }
    break;
  }

  return { nodes, nextPos: cursor };
}

/**
 * Matches a flowchart arrow token (and optional `|label|` annotation) at `pos`.
 */
function parseFlowArrow(str, pos, lineNum) {
  let cursor = pos;
  while (cursor < str.length && /\s/.test(str[cursor])) cursor++;

  let matched = null;
  for (const spec of FLOW_ARROWS) {
    if (str.startsWith(spec.token, cursor)) {
      matched = spec;
      cursor += spec.token.length;
      break;
    }
  }
  if (!matched) {
    return null;
  }

  let label = "";
  while (cursor < str.length && /\s/.test(str[cursor])) cursor++;
  if (str[cursor] === "|") {
    cursor += 1;
    const labelStart = cursor;
    let inQuotes = false;
    let endPipe = -1;
    while (cursor < str.length) {
      const ch = str[cursor];
      if (ch === "\\" && inQuotes) {
        cursor += 2;
        continue;
      }
      if (ch === '"') {
        inQuotes = !inQuotes;
        cursor += 1;
        continue;
      }
      if (!inQuotes && ch === "|") {
        endPipe = cursor;
        break;
      }
      cursor += 1;
    }
    if (endPipe < 0) {
      throw new Error(`Line ${lineNum}: Unclosed edge label pipe '|...|'`);
    }
    const rawEdgeLabel = str.slice(labelStart, endPipe).trim();
    if (
      rawEdgeLabel.startsWith('"') &&
      rawEdgeLabel.endsWith('"') &&
      rawEdgeLabel.length >= 2
    ) {
      label = rawEdgeLabel.slice(1, -1);
    } else {
      if (/[{}[\]]/.test(rawEdgeLabel)) {
        throw new Error(
          `Line ${lineNum}: Unquoted '{', '}', '[', or ']' in edge label '|${rawEdgeLabel}|' (wrap label in double quotes)`
        );
      }
      label = rawEdgeLabel;
    }
    cursor = endPipe + 1;
  }

  return {
    ...matched,
    label,
    nextPos: cursor,
  };
}

/**
 * Parses a `subgraph ...` header line into `{ id, title }`.
 */
function parseSubgraphHeader(rest, lineNum, autoIndex) {
  const trimmed = rest.trim();
  if (!trimmed) {
    return {
      id: `__subgraph_${autoIndex}`,
      title: `Group ${autoIndex}`,
      explicitId: false,
    };
  }

  // `subgraph "Quoted Title"`
  if (trimmed.startsWith('"')) {
    if (!trimmed.endsWith('"') || trimmed.length < 2) {
      throw new Error(
        `Line ${lineNum}: Malformed quoted subgraph title '${trimmed}'`
      );
    }
    const title = trimmed.slice(1, -1);
    return { id: `__subgraph_${autoIndex}`, title, explicitId: false };
  }

  // `subgraph ID["Title"]` or `subgraph ID ["Title"]` or `subgraph ID[Title]`
  const bracketMatch = /^([A-Za-z0-9_][A-Za-z0-9_.-]*)\s*\[([\s\S]+)\]$/.exec(
    trimmed
  );
  if (bracketMatch) {
    const id = bracketMatch[1];
    let title = bracketMatch[2].trim();
    if (title.startsWith('"') && title.endsWith('"') && title.length >= 2) {
      title = title.slice(1, -1);
    }
    return { id, title, explicitId: true };
  }

  // Single token `subgraph Edge` -> usable both as subgraph ID and title!
  if (/^[A-Za-z0-9_][A-Za-z0-9_.-]*$/.test(trimmed)) {
    return { id: trimmed, title: trimmed, explicitId: true };
  }

  // Unquoted multi-word title `subgraph Public Internet`
  return { id: `__subgraph_${autoIndex}`, title: trimmed, explicitId: false };
}

function parseFlowchartDiagram(header, bodyLines, headerLineNum) {
  const headerMatch = /^(flowchart|graph)(?:\s+([A-Za-z]+))?$/.exec(header);
  if (!headerMatch) {
    throw new Error(
      `Line ${headerLineNum}: Invalid flowchart header '${header}'`
    );
  }
  const keyword = headerMatch[1];
  const rawDir = headerMatch[2] ? headerMatch[2].toUpperCase() : "TD";
  if (!FLOW_DIRECTIONS.has(rawDir)) {
    throw new Error(
      `Line ${headerLineNum}: Unsupported ${keyword} direction '${headerMatch[2]}'`
    );
  }
  const direction = rawDir === "TB" ? "TD" : rawDir;

  const nodes = new Map();
  const edges = [];
  const subgraphs = [];
  const subgraphById = new Map();
  const subgraphStack = [];
  let subgraphSeq = 0;

  function ensureNode(ref, currentSubgraph) {
    let existing = nodes.get(ref.id);
    if (!existing) {
      // Check if `ref.id` is an already-declared explicit subgraph ID and has no node shape
      if (!ref.shape && ref.label === null && subgraphById.has(ref.id)) {
        return null;
      }
      existing = {
        id: ref.id,
        label: ref.label !== null ? ref.label : ref.id,
        shape: ref.shape || "rect",
        subgraphId: currentSubgraph ? currentSubgraph.id : null,
        variant: "default",
        order: nodes.size,
      };
      nodes.set(ref.id, existing);
      if (currentSubgraph && !currentSubgraph.nodeIds.includes(ref.id)) {
        currentSubgraph.nodeIds.push(ref.id);
      }
    } else {
      if (ref.label !== null) existing.label = ref.label;
      if (ref.shape) existing.shape = ref.shape;
      if (!existing.subgraphId && currentSubgraph) {
        existing.subgraphId = currentSubgraph.id;
        if (!currentSubgraph.nodeIds.includes(ref.id)) {
          currentSubgraph.nodeIds.push(ref.id);
        }
      }
    }
    return existing;
  }

  for (const { line, text } of bodyLines) {
    if (text === "end") {
      if (subgraphStack.length === 0) {
        throw new Error(
          `Line ${line}: Unexpected 'end' without open 'subgraph'`
        );
      }
      subgraphStack.pop();
      continue;
    }

    if (/^subgraph(?:\s|$)/.test(text)) {
      const rest = text.slice("subgraph".length);
      const parsed = parseSubgraphHeader(rest, line, ++subgraphSeq);
      const parent = subgraphStack[subgraphStack.length - 1] || null;
      const sg = {
        id: parsed.id,
        title: parsed.title,
        explicitId: parsed.explicitId,
        direction: null,
        parentId: parent ? parent.id : null,
        nodeIds: [],
        childSubgraphIds: [],
        order: subgraphs.length,
      };
      if (parent) {
        parent.childSubgraphIds.push(sg.id);
      }
      subgraphs.push(sg);
      if (parsed.explicitId) {
        subgraphById.set(sg.id, sg);
      }
      subgraphStack.push(sg);
      continue;
    }

    const dirMatch = /^direction\s+(\S+)$/.exec(text);
    if (dirMatch) {
      const subDir = dirMatch[1].toUpperCase();
      if (!FLOW_DIRECTIONS.has(subDir)) {
        throw new Error(`Line ${line}: Invalid direction '${dirMatch[1]}'`);
      }
      const normalizedSubDir = subDir === "TB" ? "TD" : subDir;
      if (subgraphStack.length > 0) {
        subgraphStack[subgraphStack.length - 1].direction = normalizedSubDir;
      }
      continue;
    }

    const styleMatch = /^style\s+([A-Za-z0-9_.-]+)\s+(.+)$/.exec(text);
    if (styleMatch) {
      const targetId = styleMatch[1];
      const spec = styleMatch[2].trim();
      if (!spec || !spec.includes(":")) {
        throw new Error(`Line ${line}: Invalid style directive '${text}'`);
      }
      const currentSg = subgraphStack[subgraphStack.length - 1] || null;
      const node = ensureNode(
        { id: targetId, label: null, shape: null },
        currentSg
      );
      if (node) {
        node.variant = classifyNodeStyleVariant(spec);
      }
      continue;
    }

    if (/^classDef\s+/.test(text) || /^class\s+/.test(text)) {
      continue;
    }

    const currentSg = subgraphStack[subgraphStack.length - 1] || null;
    const firstGroup = parseFlowNodeGroup(text, 0, line);
    for (const ref of firstGroup.nodes) {
      ensureNode(ref, currentSg);
    }

    let cursor = firstGroup.nextPos;
    let prevGroup = firstGroup.nodes;

    while (cursor < text.length) {
      while (cursor < text.length && /\s/.test(text[cursor])) cursor++;
      if (cursor >= text.length) break;
      if (text[cursor] === ";") {
        cursor += 1;
        while (cursor < text.length && /\s/.test(text[cursor])) cursor++;
        if (cursor >= text.length) break;
      }

      const arrow = parseFlowArrow(text, cursor, line);
      if (!arrow) {
        throw new Error(
          `Line ${line}: Unexpected syntax near '${text.slice(cursor, cursor + 40)}'`
        );
      }
      cursor = arrow.nextPos;
      while (cursor < text.length && /\s/.test(text[cursor])) cursor++;
      if (cursor >= text.length) {
        throw new Error(
          `Line ${line}: Missing target node after '${arrow.token}'`
        );
      }

      const nextGroup = parseFlowNodeGroup(text, cursor, line);
      for (const ref of nextGroup.nodes) {
        ensureNode(ref, currentSg);
      }
      for (const src of prevGroup) {
        for (const dst of nextGroup.nodes) {
          edges.push({
            from: src.id,
            to: dst.id,
            label: arrow.label,
            lineStyle: arrow.lineStyle,
            arrowStart: arrow.arrowStart,
            arrowEnd: arrow.arrowEnd,
          });
        }
      }
      prevGroup = nextGroup.nodes;
      cursor = nextGroup.nextPos;
    }
  }

  if (subgraphStack.length > 0) {
    const unclosed = subgraphStack[subgraphStack.length - 1];
    throw new Error(`Unclosed 'subgraph' block ('${unclosed.title}')`);
  }

  if (nodes.size === 0 && subgraphs.length === 0) {
    throw new Error(`Line ${headerLineNum}: Empty ${keyword} diagram`);
  }

  return {
    type: "flowchart",
    direction,
    nodes: Array.from(nodes.values()),
    edges,
    subgraphs,
    subgraphById,
  };
}

// ============================================================================
// 2. SEQUENCE DIAGRAM PARSER
// ============================================================================

const SEQ_ARROW_RE =
  /^([A-Za-z0-9_.-]+?)\s*(-->>|->>|-->|->|--x|-x|--\)|-\))([+-]?)\s*([A-Za-z0-9_.-]+)\s*:\s*(.*)$/;

function parseSequenceDiagram(bodyLines, headerLineNum) {
  const participants = new Map();
  const messages = [];
  let title = "";

  function ensureParticipant(id, label = null) {
    let p = participants.get(id);
    if (!p) {
      p = { id, label: label || id, order: participants.size };
      participants.set(id, p);
    } else if (label) {
      p.label = label;
    }
    return p;
  }

  for (const { line, text } of bodyLines) {
    const titleMatch = /^title\s*:?\s*(.+)$/i.exec(text);
    if (titleMatch) {
      title = titleMatch[1].trim();
      continue;
    }
    if (text === "autonumber") {
      continue;
    }

    const partMatch =
      /^(?:participant|actor)\s+([A-Za-z0-9_.-]+)(?:\s+as\s+(.+))?$/.exec(text);
    if (partMatch) {
      const id = partMatch[1];
      let label = partMatch[2] ? partMatch[2].trim() : id;
      if (label.startsWith('"') && label.endsWith('"') && label.length >= 2) {
        label = label.slice(1, -1);
      }
      ensureParticipant(id, label);
      continue;
    }

    const msgMatch = SEQ_ARROW_RE.exec(text);
    if (msgMatch) {
      const [, from, arrow, activation, to, rawMsg] = msgMatch;
      // Reject unescaped raw semicolons in message text (`#59;` is valid, `;` is a Mermaid syntax error).
      if (/(?<!#[A-Za-z0-9]+);/.test(rawMsg)) {
        throw new Error(
          `Line ${line}: Unescaped ';' in sequenceDiagram message (encode literal semicolons as #59;)`
        );
      }
      ensureParticipant(from);
      ensureParticipant(to);
      messages.push({
        from,
        to,
        arrow,
        activation,
        dotted: arrow.startsWith("--"),
        text: decodeMermaidEntities(rawMsg.trim()),
      });
      continue;
    }

    throw new Error(
      `Line ${line}: Invalid sequenceDiagram statement '${text.slice(0, 60)}'`
    );
  }

  if (participants.size === 0 && messages.length === 0) {
    throw new Error(`Line ${headerLineNum}: Empty sequenceDiagram`);
  }

  return {
    type: "sequenceDiagram",
    title,
    participants: Array.from(participants.values()),
    messages,
  };
}

// ============================================================================
// 3. STATE DIAGRAM V2 PARSER
// ============================================================================

function parseStateDiagram(bodyLines, headerLineNum) {
  const states = new Map();
  const transitions = [];
  let direction = "TD";

  function ensureState(rawId, label = null) {
    if (rawId === "[*]") return null;
    let st = states.get(rawId);
    if (!st) {
      st = { id: rawId, label: label || rawId, order: states.size };
      states.set(rawId, st);
    } else if (label) {
      st.label = label;
    }
    return st;
  }

  for (const { line, text } of bodyLines) {
    const dirMatch = /^direction\s+(TD|TB|BT|LR|RL)$/i.exec(text);
    if (dirMatch) {
      const d = dirMatch[1].toUpperCase();
      direction = d === "TB" ? "TD" : d;
      continue;
    }

    const stateAsMatch = /^state\s+"([^"]+)"\s+as\s+([A-Za-z0-9_.-]+)$/.exec(
      text
    );
    if (stateAsMatch) {
      ensureState(stateAsMatch[2], stateAsMatch[1]);
      continue;
    }

    const transMatch =
      /^(\[\*\]|[A-Za-z0-9_.-]+?)\s*-->\s*(\[\*\]|[A-Za-z0-9_.-]+)(?:\s*:\s*(.*))?$/.exec(
        text
      );
    if (transMatch) {
      const [, fromRaw, toRaw, rawLabel] = transMatch;
      ensureState(fromRaw);
      ensureState(toRaw);
      transitions.push({
        from: fromRaw,
        to: toRaw,
        label: rawLabel ? decodeMermaidEntities(rawLabel.trim()) : "",
      });
      continue;
    }

    const descMatch = /^([A-Za-z0-9_.-]+)\s*:\s*(.+)$/.exec(text);
    if (descMatch) {
      const st = ensureState(descMatch[1]);
      if (st && st.label === st.id) {
        st.label = `${st.id}\n${descMatch[2].trim()}`;
      }
      continue;
    }

    throw new Error(
      `Line ${line}: Invalid stateDiagram-v2 statement '${text.slice(0, 60)}'`
    );
  }

  if (states.size === 0 && transitions.length === 0) {
    throw new Error(`Line ${headerLineNum}: Empty stateDiagram-v2`);
  }

  return {
    type: "stateDiagram",
    direction,
    states: Array.from(states.values()),
    transitions,
  };
}

// ============================================================================
// 4. CLASS DIAGRAM PARSER
// ============================================================================

const CLASS_REL_RE =
  /^([A-Za-z0-9_.-]+?)(?:\s+"([^"]*)")?\s*(<\|--|\*--|o--|-->|--\*|--o|--\|>|\.\.>|\.\.\|>|--|\.\.)\s*(?:"([^"]*)"\s+)?([A-Za-z0-9_.-]+)(?:\s*:\s*(.*))?$/;

function parseClassDiagram(bodyLines, headerLineNum) {
  const classes = new Map();
  const relations = [];
  let activeClass = null;
  let activeClassLine = 0;

  function ensureClass(name) {
    let cls = classes.get(name);
    if (!cls) {
      cls = { id: name, members: [], order: classes.size };
      classes.set(name, cls);
    }
    return cls;
  }

  for (const { line, text } of bodyLines) {
    if (activeClass) {
      if (text === "}") {
        activeClass = null;
        continue;
      }
      activeClass.members.push(decodeMermaidEntities(text));
      continue;
    }

    const openBlockMatch = /^class\s+([A-Za-z0-9_.-]+)\s*\{\s*$/.exec(text);
    if (openBlockMatch) {
      activeClass = ensureClass(openBlockMatch[1]);
      activeClassLine = line;
      continue;
    }

    const inlineBlockMatch =
      /^class\s+([A-Za-z0-9_.-]+)\s*\{([^}]*)\}\s*$/.exec(text);
    if (inlineBlockMatch) {
      const cls = ensureClass(inlineBlockMatch[1]);
      const body = inlineBlockMatch[2].trim();
      if (body) {
        for (const m of body
          .split(";")
          .map((s) => s.trim())
          .filter(Boolean)) {
          cls.members.push(decodeMermaidEntities(m));
        }
      }
      continue;
    }

    const simpleClassMatch = /^class\s+([A-Za-z0-9_.-]+)$/.exec(text);
    if (simpleClassMatch) {
      ensureClass(simpleClassMatch[1]);
      continue;
    }

    const relMatch = CLASS_REL_RE.exec(text);
    if (relMatch) {
      const [, from, fromCard, arrow, toCard, to, rawLabel] = relMatch;
      ensureClass(from);
      ensureClass(to);
      relations.push({
        from,
        to,
        fromCard: fromCard || "",
        toCard: toCard || "",
        arrow,
        label: rawLabel ? decodeMermaidEntities(rawLabel.trim()) : "",
      });
      continue;
    }

    const memberMatch = /^([A-Za-z0-9_.-]+)\s*:\s*(.+)$/.exec(text);
    if (memberMatch) {
      const cls = ensureClass(memberMatch[1]);
      cls.members.push(decodeMermaidEntities(memberMatch[2].trim()));
      continue;
    }

    throw new Error(
      `Line ${line}: Invalid classDiagram statement '${text.slice(0, 60)}'`
    );
  }

  if (activeClass) {
    throw new Error(
      `Line ${activeClassLine}: Unclosed class block for '${activeClass.id}'`
    );
  }
  if (classes.size === 0) {
    throw new Error(`Line ${headerLineNum}: Empty classDiagram`);
  }

  return {
    type: "classDiagram",
    classes: Array.from(classes.values()),
    relations,
  };
}

// ============================================================================
// 5. GANTT PARSER
// ============================================================================

const ISO_DATE_RE = /^(\d{4})-(\d{2})-(\d{2})$/;
const DURATION_RE = /^(\d+(?:\.\d+)?)\s*([dwmh])$/i;
const GANTT_STATUS_TAGS = new Set(["active", "done", "crit", "milestone"]);
const DAY_MS = 86_400_000;

function parseIsoUtcMs(str) {
  const m = ISO_DATE_RE.exec(str);
  if (!m) return null;
  const year = Number.parseInt(m[1], 10);
  const month = Number.parseInt(m[2], 10);
  const day = Number.parseInt(m[3], 10);
  if (month < 1 || month > 12 || day < 1 || day > 31) return null;
  return Date.UTC(year, month - 1, day);
}

function parseDurationMs(str) {
  const m = DURATION_RE.exec(str);
  if (!m) return null;
  const val = Number.parseFloat(m[1]);
  const unit = m[2].toLowerCase();
  if (unit === "d") return val * DAY_MS;
  if (unit === "w") return val * 7 * DAY_MS;
  if (unit === "m") return val * 30 * DAY_MS;
  if (unit === "h") return (val / 24) * DAY_MS;
  return null;
}

function parseGanttDiagram(bodyLines, headerLineNum) {
  let title = "";
  let dateFormat = "YYYY-MM-DD";
  let currentSection = "General";
  const tasks = [];
  const taskById = new Map();

  for (const { line, text } of bodyLines) {
    const titleMatch = /^title\s+(.+)$/i.exec(text);
    if (titleMatch) {
      title = decodeMermaidEntities(titleMatch[1].trim());
      continue;
    }

    const dfMatch = /^dateFormat\s+(.+)$/i.exec(text);
    if (dfMatch) {
      dateFormat = dfMatch[1].trim();
      continue;
    }

    if (
      /^(?:axisFormat|tickInterval|excludes|includes|todayMarker|weekday)\s+/i.test(
        text
      )
    ) {
      continue;
    }

    const secMatch = /^section\s+(.+)$/i.exec(text);
    if (secMatch) {
      currentSection = decodeMermaidEntities(secMatch[1].trim());
      continue;
    }

    const colonIdx = text.lastIndexOf(":");
    // Guard against colons inside task names (`Wave 1: ... :active, id, 2026-09-01, 30d`).
    if (colonIdx <= 0) {
      throw new Error(
        `Line ${line}: Invalid gantt statement '${text.slice(0, 60)}'`
      );
    }

    const taskLabel = decodeMermaidEntities(text.slice(0, colonIdx).trim());
    const metaParts = text
      .slice(colonIdx + 1)
      .split(",")
      .map((p) => p.trim())
      .filter(Boolean);

    if (!taskLabel || metaParts.length < 2) {
      throw new Error(`Line ${line}: Invalid gantt task metadata in '${text}'`);
    }

    const tags = new Set();
    let idx = 0;
    while (
      idx < metaParts.length &&
      GANTT_STATUS_TAGS.has(metaParts[idx].toLowerCase())
    ) {
      tags.add(metaParts[idx].toLowerCase());
      idx += 1;
    }

    let id = null;
    let startMs;
    let endMs;

    const remaining = metaParts.slice(idx);
    if (remaining.length === 3) {
      id = remaining[0];
      startMs = resolveGanttStart(remaining[1], taskById, line);
      endMs = resolveGanttEnd(startMs, remaining[2], line);
    } else if (remaining.length === 2) {
      const maybeStart = tryResolveGanttStart(remaining[0], taskById);
      if (maybeStart !== null) {
        startMs = maybeStart;
        endMs = resolveGanttEnd(startMs, remaining[1], line);
      } else {
        throw new Error(
          `Line ${line}: Unable to parse gantt start date '${remaining[0]}'`
        );
      }
    } else {
      throw new Error(
        `Line ${line}: Unsupported gantt task parameters '${remaining.join(", ")}'`
      );
    }

    const task = {
      id: id || `task_${tasks.length + 1}`,
      label: taskLabel,
      section: currentSection,
      status: tags.has("crit")
        ? "crit"
        : tags.has("active")
          ? "active"
          : tags.has("done")
            ? "done"
            : "default",
      startMs,
      endMs: Math.max(endMs, startMs + DAY_MS),
    };
    tasks.push(task);
    taskById.set(task.id, task);
  }

  if (tasks.length === 0) {
    throw new Error(`Line ${headerLineNum}: Empty gantt diagram`);
  }

  return {
    type: "gantt",
    title,
    dateFormat,
    tasks,
  };
}

function tryResolveGanttStart(token, taskById) {
  const afterMatch = /^after\s+([A-Za-z0-9_.-]+)$/i.exec(token);
  if (afterMatch) {
    const dep = taskById.get(afterMatch[1]);
    return dep ? dep.endMs : null;
  }
  return parseIsoUtcMs(token);
}

function resolveGanttStart(token, taskById, line) {
  const ms = tryResolveGanttStart(token, taskById);
  if (ms === null) {
    throw new Error(`Line ${line}: Invalid gantt task start date '${token}'`);
  }
  return ms;
}

function resolveGanttEnd(startMs, token, line) {
  const dur = parseDurationMs(token);
  if (dur !== null) {
    return startMs + dur;
  }
  const iso = parseIsoUtcMs(token);
  if (iso !== null) {
    return iso;
  }
  throw new Error(
    `Line ${line}: Invalid gantt task duration or end date '${token}'`
  );
}

// ============================================================================
// 6. ER DIAGRAM PARSER
// ============================================================================

const ER_REL_RE =
  /^([A-Za-z0-9_.-]+)\s+(\|\||\|o|o\||\}\||\|\{|\}o|o\{)(--|\.\.)(\|\||\|o|o\||\}\||\|\{|\}o|o\{)\s+([A-Za-z0-9_.-]+)\s*:\s*(.+)$/;

function normalizeErCardinality(token, side) {
  if (token === "||") return "one";
  if (token === "|o" || token === "o|") return "zero-or-one";
  if (token === "}o" || token === "o{") return "zero-or-many";
  if (token === "}|" || token === "|{") return "one-or-many";
  return side === "left" ? "one" : "zero-or-many";
}

function parseErDiagram(bodyLines, headerLineNum) {
  const entities = new Map();
  const relations = [];
  let activeEntity = null;
  let activeLine = 0;

  function ensureEntity(name) {
    let ent = entities.get(name);
    if (!ent) {
      ent = { id: name, attributes: [], order: entities.size };
      entities.set(name, ent);
    }
    return ent;
  }

  for (const { line, text } of bodyLines) {
    if (activeEntity) {
      if (text === "}") {
        activeEntity = null;
        continue;
      }
      activeEntity.attributes.push(decodeMermaidEntities(text));
      continue;
    }

    const blockOpen = /^([A-Za-z0-9_.-]+)\s*\{\s*$/.exec(text);
    if (blockOpen) {
      activeEntity = ensureEntity(blockOpen[1]);
      activeLine = line;
      continue;
    }

    const relMatch = ER_REL_RE.exec(text);
    if (relMatch) {
      const [, leftEnt, leftCard, lineToken, rightCard, rightEnt, rawLabel] =
        relMatch;
      ensureEntity(leftEnt);
      ensureEntity(rightEnt);
      let label = rawLabel.trim();
      if (label.startsWith('"') && label.endsWith('"') && label.length >= 2) {
        label = label.slice(1, -1);
      }
      relations.push({
        from: leftEnt,
        to: rightEnt,
        leftCard: normalizeErCardinality(leftCard, "left"),
        rightCard: normalizeErCardinality(rightCard, "right"),
        dotted: lineToken === "..",
        label: decodeMermaidEntities(label),
      });
      continue;
    }

    const soloEnt = /^([A-Za-z0-9_.-]+)$/.exec(text);
    if (soloEnt) {
      ensureEntity(soloEnt[1]);
      continue;
    }

    throw new Error(
      `Line ${line}: Invalid erDiagram statement '${text.slice(0, 60)}'`
    );
  }

  if (activeEntity) {
    throw new Error(
      `Line ${activeLine}: Unclosed entity block for '${activeEntity.id}'`
    );
  }
  if (entities.size === 0) {
    throw new Error(`Line ${headerLineNum}: Empty erDiagram`);
  }

  return {
    type: "erDiagram",
    entities: Array.from(entities.values()),
    relations,
  };
}

// ============================================================================
// TOP-LEVEL DISPATCHER & VALIDATOR
// ============================================================================

/**
 * Parses and strictly validates a Mermaid diagram source string.
 * @param {string} source
 */
export function parseMermaidDiagram(source) {
  const lines = preprocessLogicalLines(source);
  if (lines.length === 0) {
    throw new Error("Empty Mermaid diagram");
  }

  const { line: headerLine, text: header } = lines[0];
  const bodyLines = lines.slice(1);

  if (/^(?:flowchart|graph)(?:\s|$)/.test(header)) {
    return parseFlowchartDiagram(header, bodyLines, headerLine);
  }
  if (header === "sequenceDiagram") {
    return parseSequenceDiagram(bodyLines, headerLine);
  }
  if (header === "stateDiagram-v2") {
    return parseStateDiagram(bodyLines, headerLine);
  }
  if (header === "classDiagram") {
    return parseClassDiagram(bodyLines, headerLine);
  }
  if (header === "gantt") {
    return parseGanttDiagram(bodyLines, headerLine);
  }
  if (header === "erDiagram") {
    return parseErDiagram(bodyLines, headerLine);
  }

  throw new Error(
    `Line ${headerLine}: Unsupported or invalid Mermaid diagram header '${header.slice(0, 50)}'`
  );
}

/**
 * Validates a Mermaid diagram source string, throwing on syntax errors.
 * @param {string} source
 * @returns {{ type: string }}
 */
export function validateMermaidSyntax(source) {
  const ast = parseMermaidDiagram(source);
  return { type: ast.type };
}

// ============================================================================
// LAYERED GRAPH LAYOUT ENGINE (Flowchart, State, Class, ER)
// ============================================================================

/**
 * Computes intrinsic `{ w, h, lines }` box dimensions for a graph node.
 */
function computeNodeDimensions(node) {
  if (node.shape === "start") {
    return { w: 22, h: 22, lines: [] };
  }
  if (node.shape === "end") {
    return { w: 26, h: 26, lines: [] };
  }
  if (node.shape === "classBox") {
    const headerW = measureMonoWidth(node.label, MONO_CHAR_WIDTH + 0.4) + 32;
    let memberMaxW = 0;
    for (const m of node.members || []) {
      memberMaxW = Math.max(
        memberMaxW,
        measureMonoWidth(m, MONO_CHAR_WIDTH) + 28
      );
    }
    const w = Math.max(150, headerW, memberMaxW);
    const memberCount = (node.members || []).length;
    const h = 34 + (memberCount > 0 ? 12 + memberCount * 19 : 8);
    return { w, h, lines: [node.label] };
  }
  if (node.shape === "erBox") {
    const headerW = measureMonoWidth(node.label, MONO_CHAR_WIDTH + 0.4) + 32;
    let attrMaxW = 0;
    for (const a of node.attributes || []) {
      attrMaxW = Math.max(attrMaxW, measureMonoWidth(a, MONO_CHAR_WIDTH) + 28);
    }
    const w = Math.max(164, headerW, attrMaxW);
    const attrCount = (node.attributes || []).length;
    const h = attrCount > 0 ? 32 + 10 + attrCount * 18 : 38;
    return { w, h, lines: [node.label] };
  }

  const lines = splitLabelLines(node.label);
  let maxLineW = 0;
  for (const l of lines) {
    maxLineW = Math.max(maxLineW, measureTextWidth(l, FONT_CHAR_WIDTH));
  }
  const textH = lines.length * 18;

  if (node.shape === "diamond") {
    const w = Math.max(128, Math.ceil(maxLineW * 1.48) + 44);
    const h = Math.max(66, Math.ceil(textH * 1.55) + 34);
    return { w, h, lines };
  }
  if (node.shape === "cylinder") {
    const w = Math.max(118, maxLineW + 34);
    const h = Math.max(52, textH + 30);
    return { w, h, lines };
  }

  const w = Math.max(88, maxLineW + 30);
  const h = Math.max(40, textH + 20);
  return { w, h, lines };
}

/**
 * Runs a deterministic Sugiyama-style layered layout on `{ nodes, edges, subgraphs, direction }`.
 * Returns positioned `{ width, height, nodes, edges, subgraphs }`.
 */
function layoutLayeredGraph({
  direction = "TD",
  nodes: rawNodes,
  edges: rawEdges,
  subgraphs: rawSubgraphs = [],
  maxPerRank = 5,
  rankGap = 68,
  nodeGap = 28,
  sideMargin = 16,
}) {
  const isHorizontal = direction === "LR" || direction === "RL";
  const isReversed = direction === "BT" || direction === "RL";

  const sgMap = new Map();
  for (const sg of rawSubgraphs) {
    sgMap.set(sg.id, { ...sg });
  }

  // Identify compound subgraphs with an explicit overriding `direction` (e.g., `direction LR` inside `flowchart TB`).
  const embeddedSubgraphs = new Map();
  const absorbedNodeIds = new Set();

  for (const sg of rawSubgraphs) {
    if (
      sg.direction &&
      sg.direction !== direction &&
      sg.childSubgraphIds.length === 0 &&
      sg.nodeIds.length > 0
    ) {
      const subNodeSet = new Set(sg.nodeIds);
      const internalNodes = rawNodes.filter((n) => subNodeSet.has(n.id));
      const internalEdges = rawEdges.filter(
        (e) => subNodeSet.has(e.from) && subNodeSet.has(e.to)
      );
      const hasCrossNodeEdges = rawEdges.some(
        (e) =>
          (subNodeSet.has(e.from) && !subNodeSet.has(e.to)) ||
          (!subNodeSet.has(e.from) && subNodeSet.has(e.to))
      );

      if (!hasCrossNodeEdges && internalNodes.length > 0) {
        const subLayout = layoutLayeredGraph({
          direction: sg.direction,
          nodes: internalNodes,
          edges: internalEdges,
          subgraphs: [],
          maxPerRank: Math.max(8, internalNodes.length),
          rankGap: 28,
          nodeGap: 22,
        });
        const titleW = measureTextWidth(sg.title, FONT_CHAR_WIDTH + 0.4) + 36;
        const padX = 18;
        const padTop = 36;
        const padBottom = 16;
        const boxW = Math.max(titleW, subLayout.width + padX * 2);
        const boxH = subLayout.height + padTop + padBottom;
        embeddedSubgraphs.set(sg.id, {
          sg,
          subLayout,
          w: boxW,
          h: boxH,
          padTop,
        });
        for (const id of sg.nodeIds) {
          absorbedNodeIds.add(id);
        }
      }
    }
  }

  // Build active layout node list (regular nodes + super-nodes for embedded subgraphs).
  const layoutNodes = [];
  const nodeById = new Map();

  for (const n of rawNodes) {
    if (absorbedNodeIds.has(n.id)) continue;
    const dims = computeNodeDimensions(n);
    const ln = {
      ...n,
      ...dims,
      x: 0,
      y: 0,
      isEmbeddedSubgraph: false,
    };
    layoutNodes.push(ln);
    nodeById.set(ln.id, ln);
  }

  for (const [sgId, emb] of embeddedSubgraphs.entries()) {
    const ln = {
      id: sgId,
      label: emb.sg.title,
      shape: "embeddedSubgraph",
      subgraphId: emb.sg.parentId || null,
      variant: "default",
      order: emb.sg.order,
      w: emb.w,
      h: emb.h,
      lines: [emb.sg.title],
      x: 0,
      y: 0,
      isEmbeddedSubgraph: true,
      embedded: emb,
    };
    layoutNodes.push(ln);
    nodeById.set(ln.id, ln);
  }

  // Filter edges at this level (remapping subgraph endpoints if non-embedded).
  const activeEdges = [];
  const orderingPairs = [];

  function resolveMembersOfSubgraph(sgId) {
    const sg = sgMap.get(sgId);
    if (!sg) return [];
    if (nodeById.has(sgId)) return [sgId];
    const members = [...sg.nodeIds.filter((id) => nodeById.has(id))];
    for (const childId of sg.childSubgraphIds || []) {
      members.push(...resolveMembersOfSubgraph(childId));
    }
    return members;
  }

  for (const e of rawEdges) {
    if (absorbedNodeIds.has(e.from) && absorbedNodeIds.has(e.to)) {
      continue;
    }
    const hasFromNode = nodeById.has(e.from);
    const hasToNode = nodeById.has(e.to);

    if (hasFromNode && hasToNode) {
      activeEdges.push({ ...e });
      if (e.from !== e.to) {
        orderingPairs.push([e.from, e.to]);
      }
    } else {
      const fromMembers = hasFromNode
        ? [e.from]
        : resolveMembersOfSubgraph(e.from);
      const toMembers = hasToNode ? [e.to] : resolveMembersOfSubgraph(e.to);
      for (const fm of fromMembers) {
        for (const tm of toMembers) {
          if (fm !== tm) orderingPairs.push([fm, tm]);
        }
      }
      if (
        (hasFromNode || sgMap.has(e.from)) &&
        (hasToNode || sgMap.has(e.to))
      ) {
        activeEdges.push({ ...e });
      }
    }
  }

  // Break cycles via DFS ordering and assign longest-path ranks.
  const adj = new Map();
  for (const n of layoutNodes) adj.set(n.id, []);
  for (const [u, v] of orderingPairs) {
    if (adj.has(u) && adj.has(v)) {
      adj.get(u).push(v);
    }
  }

  const visited = new Set();
  const inStack = new Set();
  const dagEdges = [];
  const seenDagPair = new Set();

  function dfs(u) {
    visited.add(u);
    inStack.add(u);
    for (const v of adj.get(u) || []) {
      const key = `${u}->${v}`;
      if (seenDagPair.has(key)) continue;
      if (!inStack.has(v)) {
        seenDagPair.add(key);
        dagEdges.push([u, v]);
        if (!visited.has(v)) dfs(v);
      }
    }
    inStack.delete(u);
  }

  for (const n of layoutNodes) {
    if (!visited.has(n.id)) dfs(n.id);
  }

  const indeg = new Map();
  const dagOut = new Map();
  const dagIn = new Map();
  const rank = new Map();
  for (const n of layoutNodes) {
    indeg.set(n.id, 0);
    dagOut.set(n.id, []);
    dagIn.set(n.id, []);
    rank.set(n.id, 0);
  }
  for (const [u, v] of dagEdges) {
    dagOut.get(u).push(v);
    dagIn.get(v).push(u);
    indeg.set(v, (indeg.get(v) || 0) + 1);
  }

  // If a diagram has subgraphs in sequential tiers and disconnected nodes within subgraphs,
  // respect subgraph declaration order for zero-degree roots only when subgraphs have cross-edges.
  const queue = [];
  for (const n of layoutNodes) {
    if ((indeg.get(n.id) || 0) === 0) queue.push(n.id);
  }

  let qHead = 0;
  while (qHead < queue.length) {
    const u = queue[qHead++];
    const rU = rank.get(u) || 0;
    for (const v of dagOut.get(u) || []) {
      if (rU + 1 > (rank.get(v) || 0)) {
        rank.set(v, rU + 1);
      }
      indeg.set(v, indeg.get(v) - 1);
      if (indeg.get(v) === 0) {
        queue.push(v);
      }
    }
  }

  // Align disconnected nodes inside a subgraph to that subgraph's minimum rank so members stay cohesive.
  for (const sg of rawSubgraphs) {
    if (embeddedSubgraphs.has(sg.id)) continue;
    const memberRanks = sg.nodeIds
      .filter((id) => nodeById.has(id))
      .filter(
        (id) =>
          (dagIn.get(id)?.length || 0) > 0 || (dagOut.get(id)?.length || 0) > 0
      )
      .map((id) => rank.get(id));
    if (memberRanks.length > 0) {
      const minSgRank = Math.min(...memberRanks);
      for (const id of sg.nodeIds) {
        if (!nodeById.has(id)) continue;
        if (
          (dagIn.get(id)?.length || 0) === 0 &&
          (dagOut.get(id)?.length || 0) === 0
        ) {
          rank.set(id, minSgRank);
        }
      }
    }
  }

  // If multiple top-level subgraphs are completely disconnected from each other (e.g. parallel architectural pillars),
  // stack disconnected subgraph components cleanly so they don'tstretch ultra-wide.
  const topSubgraphs = rawSubgraphs.filter(
    (sg) => !sg.parentId && !embeddedSubgraphs.has(sg.id)
  );
  if (topSubgraphs.length > 1 && !isHorizontal) {
    let nextFloorRank = 0;
    for (const sg of topSubgraphs) {
      const allDescendantIds = resolveMembersOfSubgraph(sg.id);
      if (allDescendantIds.length === 0) continue;
      const descendantSet = new Set(allDescendantIds);
      const hasIncomingExternal = dagEdges.some(
        ([u, v]) => !descendantSet.has(u) && descendantSet.has(v)
      );
      const hasOutgoingExternal = dagEdges.some(
        ([u, v]) => descendantSet.has(u) && !descendantSet.has(v)
      );
      if (!hasIncomingExternal && !hasOutgoingExternal && nextFloorRank > 0) {
        const minCur = Math.min(
          ...allDescendantIds.map((id) => rank.get(id) || 0)
        );
        const shift = nextFloorRank - minCur;
        if (shift > 0) {
          for (const id of allDescendantIds) {
            rank.set(id, (rank.get(id) || 0) + shift);
          }
        }
      }
      const maxCur = Math.max(
        ...allDescendantIds.map((id) => rank.get(id) || 0)
      );
      nextFloorRank = Math.max(nextFloorRank, maxCur + 1);
    }
  }

  // Group nodes by base rank and order within each rank via subgraph affinity + barycenter.
  const maxRank = layoutNodes.reduce(
    (acc, n) => Math.max(acc, rank.get(n.id) || 0),
    0
  );
  const baseLayers = Array.from({ length: maxRank + 1 }, () => []);
  for (const n of layoutNodes) {
    baseLayers[rank.get(n.id) || 0].push(n);
  }

  function subgraphSortKey(n) {
    if (!n.subgraphId) return 9999;
    const pathOrders = [];
    let cur = sgMap.get(n.subgraphId);
    while (cur) {
      pathOrders.unshift(cur.order);
      cur = cur.parentId ? sgMap.get(cur.parentId) : null;
    }
    return pathOrders.reduce((acc, v) => acc * 100 + (v + 1), 0);
  }

  // Two-pass barycenter heuristic while keeping sibling subgraph members contiguous.
  const posInLayer = new Map();
  for (let r = 0; r <= maxRank; r++) {
    baseLayers[r].sort((a, b) => {
      const sgDiff = subgraphSortKey(a) - subgraphSortKey(b);
      if (sgDiff !== 0) return sgDiff;
      return a.order - b.order;
    });
    baseLayers[r].forEach((n, i) => posInLayer.set(n.id, i));
  }

  for (let pass = 0; pass < 2; pass++) {
    for (let r = 1; r <= maxRank; r++) {
      baseLayers[r].sort((a, b) => {
        const sgDiff = subgraphSortKey(a) - subgraphSortKey(b);
        if (sgDiff !== 0) return sgDiff;
        const predsA = dagIn.get(a.id) || [];
        const predsB = dagIn.get(b.id) || [];
        const baryA =
          predsA.length > 0
            ? predsA.reduce((s, p) => s + (posInLayer.get(p) ?? 0), 0) /
              predsA.length
            : a.order;
        const baryB =
          predsB.length > 0
            ? predsB.reduce((s, p) => s + (posInLayer.get(p) ?? 0), 0) /
              predsB.length
            : b.order;
        return baryA !== baryB ? baryA - baryB : a.order - b.order;
      });
      baseLayers[r].forEach((n, i) => posInLayer.set(n.id, i));
    }
  }

  // Wrap overly wide layers (> maxPerRank) into balanced visual rows while keeping subgraph chunks together.
  const visualRows = [];
  for (const layer of baseLayers) {
    if (layer.length === 0) continue;
    if (layer.length <= maxPerRank) {
      visualRows.push({ nodes: layer, isWrappedContinuation: false });
    } else {
      // Split by subgraph first so two different subgraphs never share a wrapped sub-row clumsily.
      let idx = 0;
      let firstChunk = true;
      while (idx < layer.length) {
        const sgId = layer[idx].subgraphId;
        let end = idx;
        while (end < layer.length && layer[end].subgraphId === sgId) {
          end += 1;
        }
        const group = layer.slice(idx, end);
        for (let k = 0; k < group.length; k += maxPerRank) {
          visualRows.push({
            nodes: group.slice(k, k + maxPerRank),
            isWrappedContinuation: !firstChunk,
          });
          firstChunk = false;
        }
        idx = end;
      }
    }
  }

  if (isReversed) {
    visualRows.reverse();
  }

  // Compute Edge Label extra spacing between consecutive visual rows when many labeled edges cross.
  const nodeVisualRow = new Map();
  visualRows.forEach((row, rIdx) => {
    for (const n of row.nodes) nodeVisualRow.set(n.id, rIdx);
  });

  // Measure cross-axis span of each row and primary-axis thickness.
  const extraSubgraphGap = 36;
  const rowMetrics = visualRows.map((row, rIdx) => {
    let crossSpan = 0;
    let primaryThickness = 0;
    for (let i = 0; i < row.nodes.length; i++) {
      const n = row.nodes[i];
      const nCross = isHorizontal ? n.h : n.w;
      const nPrim = isHorizontal ? n.w : n.h;
      crossSpan += nCross;
      primaryThickness = Math.max(primaryThickness, nPrim);
      if (i > 0) {
        const prev = row.nodes[i - 1];
        crossSpan +=
          prev.subgraphId !== n.subgraphId
            ? nodeGap + extraSubgraphGap
            : nodeGap;
      }
    }

    // Add top header clearance if any subgraph starts on this row.
    let preGap = rIdx === 0 ? 0 : row.isWrappedContinuation ? 34 : rankGap;
    if (rIdx > 0 && !row.isWrappedContinuation) {
      const prevSgIds = new Set(
        visualRows[rIdx - 1].nodes.map((n) => n.subgraphId)
      );
      const startsNewSubgraph = row.nodes.some(
        (n) => n.subgraphId && !prevSgIds.has(n.subgraphId)
      );
      if (startsNewSubgraph) {
        preGap += 44;
      }
      const hasLabeledCrossEdge = activeEdges.some(
        (e) =>
          e.label &&
          nodeVisualRow.get(e.from) === rIdx - 1 &&
          nodeVisualRow.get(e.to) === rIdx
      );
      if (hasLabeledCrossEdge) {
        preGap += 18;
      }
    }

    return { crossSpan, primaryThickness, preGap };
  });

  // Account for minimum subgraph title widths so narrow single-node subgraphs have enough room for their title.
  let maxCrossSpan = Math.max(160, ...rowMetrics.map((m) => m.crossSpan));
  for (const sg of rawSubgraphs) {
    if (embeddedSubgraphs.has(sg.id)) continue;
    const titleW = measureTextWidth(sg.title, FONT_CHAR_WIDTH + 0.4) + 40;
    if (!isHorizontal) {
      maxCrossSpan = Math.max(maxCrossSpan, titleW);
    }
  }

  const outerPadX = 36;
  const outerPadTop = rawSubgraphs.some((sg) => !embeddedSubgraphs.has(sg.id))
    ? 52
    : 28;

  let primaryCursor = isHorizontal ? outerPadX : outerPadTop;

  for (let rIdx = 0; rIdx < visualRows.length; rIdx++) {
    const row = visualRows[rIdx];
    const m = rowMetrics[rIdx];
    primaryCursor += m.preGap;

    let crossCursor =
      (isHorizontal ? outerPadTop : outerPadX) +
      (maxCrossSpan - m.crossSpan) / 2;

    for (let i = 0; i < row.nodes.length; i++) {
      const n = row.nodes[i];
      if (i > 0) {
        const prev = row.nodes[i - 1];
        crossCursor +=
          prev.subgraphId !== n.subgraphId
            ? nodeGap + extraSubgraphGap
            : nodeGap;
      }
      if (isHorizontal) {
        n.x = primaryCursor + (m.primaryThickness - n.w) / 2;
        n.y = crossCursor;
        crossCursor += n.h;
      } else {
        n.x = crossCursor;
        n.y = primaryCursor + (m.primaryThickness - n.h) / 2;
        crossCursor += n.w;
      }
    }

    primaryCursor += m.primaryThickness;
  }

  // Compute subgraph bounding boxes bottom-up (children before parents).
  const subgraphBoxes = new Map();
  const sgDepth = (sg) => {
    let d = 0;
    let cur = sg;
    while (cur && cur.parentId) {
      d += 1;
      cur = sgMap.get(cur.parentId);
    }
    return d;
  };
  const sortedSubgraphs = [...rawSubgraphs].sort(
    (a, b) => sgDepth(b) - sgDepth(a)
  );

  for (const sg of sortedSubgraphs) {
    if (embeddedSubgraphs.has(sg.id)) {
      const superNode = nodeById.get(sg.id);
      if (superNode) {
        subgraphBoxes.set(sg.id, {
          id: sg.id,
          title: sg.title,
          x: superNode.x,
          y: superNode.y,
          w: superNode.w,
          h: superNode.h,
          depth: sgDepth(sg),
          isEmbedded: true,
        });
      }
      continue;
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const nid of sg.nodeIds) {
      const n = nodeById.get(nid);
      if (!n) continue;
      minX = Math.min(minX, n.x);
      minY = Math.min(minY, n.y);
      maxX = Math.max(maxX, n.x + n.w);
      maxY = Math.max(maxY, n.y + n.h);
    }
    for (const childId of sg.childSubgraphIds || []) {
      const childBox = subgraphBoxes.get(childId);
      if (!childBox) continue;
      minX = Math.min(minX, childBox.x);
      minY = Math.min(minY, childBox.y);
      maxX = Math.max(maxX, childBox.x + childBox.w);
      maxY = Math.max(maxY, childBox.y + childBox.h);
    }

    if (!Number.isFinite(minX)) continue;

    const padSide = 16;
    const padTop = 34;
    const padBottom = 14;
    let boxX = minX - padSide;
    const boxY = minY - padTop;
    let boxW = maxX - minX + padSide * 2;
    const boxH = maxY - minY + padTop + padBottom;

    const minTitleW = measureTextWidth(sg.title, FONT_CHAR_WIDTH + 0.4) + 32;
    if (boxW < minTitleW) {
      const extra = minTitleW - boxW;
      boxX -= extra / 2;
      boxW = minTitleW;
    }

    subgraphBoxes.set(sg.id, {
      id: sg.id,
      title: sg.title,
      x: boxX,
      y: boxY,
      w: boxW,
      h: boxH,
      depth: sgDepth(sg),
      isEmbedded: false,
    });
  }

  // Expand embedded subgraph children into absolute coordinates and append their internal edges.
  const finalNodes = [];
  const finalEdges = [...activeEdges];

  for (const n of layoutNodes) {
    if (n.isEmbeddedSubgraph) {
      const { subLayout, padTop } = n.embedded;
      const offsetX = n.x + (n.w - subLayout.width) / 2;
      const offsetY = n.y + padTop - 14;
      for (const childNode of subLayout.nodes) {
        finalNodes.push({
          ...childNode,
          x: childNode.x + offsetX,
          y: childNode.y + offsetY,
        });
      }
      for (const childEdge of subLayout.edges) {
        finalEdges.push({
          ...childEdge,
          __offsetX: offsetX,
          __offsetY: offsetY,
        });
      }
    } else {
      finalNodes.push(n);
    }
  }

  // Normalize global bounding box so nothing has negative x/y and self-loops have right-side room.
  const allBoxes = [
    ...finalNodes.map((n) => ({ x: n.x, y: n.y, w: n.w, h: n.h })),
    ...Array.from(subgraphBoxes.values()).map((b) => ({
      x: b.x,
      y: b.y,
      w: b.w,
      h: b.h,
    })),
  ];

  // Reserve extra right margin if any node has a self-loop.
  const finalNodeMap = new Map(finalNodes.map((n) => [n.id, n]));
  for (const e of finalEdges) {
    if (e.from === e.to) {
      const target = finalNodeMap.get(e.from) || subgraphBoxes.get(e.from);
      if (target) {
        const labelExtra = e.label
          ? measureTextWidth(e.label, EDGE_LABEL_CHAR_WIDTH) + 24
          : 0;
        allBoxes.push({
          x: target.x,
          y: target.y - 16,
          w: target.w + 48 + labelExtra,
          h: target.h + 32,
        });
      }
    }
  }

  let globalMinX = Infinity;
  let globalMinY = Infinity;
  let globalMaxX = -Infinity;
  let globalMaxY = -Infinity;
  for (const b of allBoxes) {
    globalMinX = Math.min(globalMinX, b.x);
    globalMinY = Math.min(globalMinY, b.y);
    globalMaxX = Math.max(globalMaxX, b.x + b.w);
    globalMaxY = Math.max(globalMaxY, b.y + b.h);
  }
  if (!Number.isFinite(globalMinX)) {
    globalMinX = 0;
    globalMinY = 0;
    globalMaxX = 240;
    globalMaxY = 120;
  }

  const marginX = Math.max(16, sideMargin);
  const marginY = 16;
  const shiftX = marginX - globalMinX;
  const shiftY = marginY - globalMinY;
  for (const n of finalNodes) {
    n.x += shiftX;
    n.y += shiftY;
  }
  for (const b of subgraphBoxes.values()) {
    b.x += shiftX;
    b.y += shiftY;
  }

  const totalWidth = Math.ceil(globalMaxX - globalMinX + marginX * 2);
  const totalHeight = Math.ceil(globalMaxY - globalMinY + marginY * 2);

  // Sort subgraphs outer-first so parent backgrounds paint beneath nested child subgraphs.
  const orderedSubgraphs = Array.from(subgraphBoxes.values()).sort(
    (a, b) => a.depth - b.depth
  );

  return {
    width: totalWidth,
    height: totalHeight,
    nodes: finalNodes,
    edges: finalEdges,
    subgraphs: orderedSubgraphs,
    direction,
  };
}

// ============================================================================
// GEOMETRY & SVG SERIALIZATION HELPERS
// ============================================================================

/**
 * Computes the intersection point on `box`'s boundary heading toward `(tx, ty)`.
 */
function intersectBoxPort(box, tx, ty) {
  const cx = box.x + box.w / 2;
  const cy = box.y + box.h / 2;
  const dx = tx - cx;
  const dy = ty - cy;
  if (Math.abs(dx) < 0.01 && Math.abs(dy) < 0.01) {
    return { x: cx, y: box.y + box.h };
  }

  if (box.shape === "start" || box.shape === "end" || box.shape === "circle") {
    const r = Math.min(box.w, box.h) / 2;
    const len = Math.hypot(dx, dy) || 1;
    return { x: cx + (dx / len) * r, y: cy + (dy / len) * r };
  }

  if (box.shape === "diamond") {
    const hw = box.w / 2;
    const hh = box.h / 2;
    const denom = Math.abs(dx) / hw + Math.abs(dy) / hh || 1;
    const t = 1 / denom;
    return { x: cx + dx * t, y: cy + dy * t };
  }

  const hw = box.w / 2;
  const hh = box.h / 2;
  const scaleX = Math.abs(dx) > 0.001 ? hw / Math.abs(dx) : Infinity;
  const scaleY = Math.abs(dy) > 0.001 ? hh / Math.abs(dy) : Infinity;
  const scale = Math.min(scaleX, scaleY);
  return { x: cx + dx * scale, y: cy + dy * scale };
}

/**
 * Renders an arrowhead polygon at `(tipX, tipY)` pointing along angle `rad`.
 */
function renderArrowhead(tipX, tipY, rad, kind = "filled") {
  const len = kind === "inheritance" ? 11 : 9;
  const halfW = kind === "inheritance" ? 5.5 : 4.5;
  const cos = Math.cos(rad);
  const sin = Math.sin(rad);
  const bx = tipX - cos * len;
  const by = tipY - sin * len;
  const p1x = bx - sin * halfW;
  const p1y = by + cos * halfW;
  const p2x = bx + sin * halfW;
  const p2y = by - cos * halfW;

  if (kind === "inheritance") {
    return `<polygon class="mermaid-arrowhead mermaid-arrowhead--hollow" points="${fmt(tipX)},${fmt(tipY)} ${fmt(p1x)},${fmt(p1y)} ${fmt(p2x)},${fmt(p2y)}" />`;
  }
  if (kind === "open") {
    return `<path class="mermaid-arrowhead-open" d="M ${fmt(p1x)} ${fmt(p1y)} L ${fmt(tipX)} ${fmt(tipY)} L ${fmt(p2x)} ${fmt(p2y)}" />`;
  }
  return `<polygon class="mermaid-arrowhead" points="${fmt(tipX)},${fmt(tipY)} ${fmt(p1x)},${fmt(p1y)} ${fmt(p2x)},${fmt(p2y)}" />`;
}

/**
 * Renders ER Crow's foot notation at `(px, py)` facing inward along `rad` (angle from peer toward entity).
 */
function renderErEndpointMarker(px, py, rad, cardinality) {
  const cos = Math.cos(rad);
  const sin = Math.sin(rad);
  const nx = -sin;
  const ny = cos;
  const parts = [];

  function tickAt(distFromEntity, halfSpan = 5.5) {
    const cx = px - cos * distFromEntity;
    const cy = py - sin * distFromEntity;
    return `<line class="mermaid-er-marker" x1="${fmt(cx - nx * halfSpan)}" y1="${fmt(cy - ny * halfSpan)}" x2="${fmt(cx + nx * halfSpan)}" y2="${fmt(cy + ny * halfSpan)}" />`;
  }

  function circleAt(distFromEntity, r = 4) {
    const cx = px - cos * distFromEntity;
    const cy = py - sin * distFromEntity;
    return `<circle class="mermaid-er-circle" cx="${fmt(cx)}" cy="${fmt(cy)}" r="${r}" />`;
  }

  function crowsFoot() {
    const forkX = px - cos * 10;
    const forkY = py - sin * 10;
    return `<path class="mermaid-er-marker" d="M ${fmt(px - nx * 6)} ${fmt(py - ny * 6)} L ${fmt(forkX)} ${fmt(forkY)} L ${fmt(px + nx * 6)} ${fmt(py + ny * 6)}" />`;
  }

  if (cardinality === "one") {
    parts.push(tickAt(5));
    parts.push(tickAt(10));
  } else if (cardinality === "zero-or-one") {
    parts.push(tickAt(5));
    parts.push(circleAt(13));
  } else if (cardinality === "one-or-many") {
    parts.push(crowsFoot());
    parts.push(tickAt(12));
  } else {
    parts.push(crowsFoot());
    parts.push(circleAt(15));
  }
  return parts.join("");
}

/**
 * Renders centered multi-line `<text>` inside `(cx, cy)`.
 */
function renderMultilineText(
  lines,
  cx,
  cy,
  className = "mermaid-node-text",
  lineHeight = 18
) {
  if (lines.length === 0 || (lines.length === 1 && lines[0] === "")) return "";
  if (lines.length === 1) {
    return `<text class="${className}" x="${fmt(cx)}" y="${fmt(cy)}" text-anchor="middle" dominant-baseline="central">${escapeXml(lines[0])}</text>`;
  }
  const startY = cy - ((lines.length - 1) * lineHeight) / 2;
  const tspans = lines
    .map(
      (line, idx) =>
        `<tspan x="${fmt(cx)}" y="${fmt(startY + idx * lineHeight)}">${escapeXml(line)}</tspan>`
    )
    .join("");
  return `<text class="${className}" text-anchor="middle" dominant-baseline="central">${tspans}</text>`;
}

/**
 * Renders a single positioned node (`rect`, `round`, `stadium`, `cylinder`, `diamond`, `start`, `end`, `classBox`, `erBox`).
 */
function renderGraphNodeSvg(node) {
  const { x, y, w, h, lines } = node;
  const cx = x + w / 2;
  const cy = y + h / 2;
  const variantClass =
    node.variant && node.variant !== "default"
      ? ` mermaid-node--${node.variant}`
      : "";

  if (node.shape === "start") {
    return `<g class="mermaid-node mermaid-node--state-start"><circle class="mermaid-state-start" cx="${fmt(cx)}" cy="${fmt(cy)}" r="9" /></g>`;
  }

  if (node.shape === "end") {
    return `<g class="mermaid-node mermaid-node--state-end"><circle class="mermaid-state-end-outer" cx="${fmt(cx)}" cy="${fmt(cy)}" r="11" /><circle class="mermaid-state-end-inner" cx="${fmt(cx)}" cy="${fmt(cy)}" r="6" /></g>`;
  }

  if (node.shape === "classBox") {
    const headerH = 32;
    const memberSvg = (node.members || [])
      .map(
        (m, idx) =>
          `<text class="mermaid-class-member" x="${fmt(x + 12)}" y="${fmt(y + headerH + 16 + idx * 19)}" dominant-baseline="central">${escapeXml(m)}</text>`
      )
      .join("");
    const divider =
      (node.members || []).length > 0
        ? `<line class="mermaid-class-divider" x1="${fmt(x)}" y1="${fmt(y + headerH)}" x2="${fmt(x + w)}" y2="${fmt(y + headerH)}" />`
        : "";
    return `<g class="mermaid-node mermaid-node--class"><rect class="mermaid-node-shape" x="${fmt(x)}" y="${fmt(y)}" width="${fmt(w)}" height="${fmt(h)}" rx="6" />${divider}<text class="mermaid-class-title" x="${fmt(cx)}" y="${fmt(y + headerH / 2)}" text-anchor="middle" dominant-baseline="central">${escapeXml(node.label)}</text>${memberSvg}</g>`;
  }

  if (node.shape === "erBox") {
    const attrs = node.attributes || [];
    if (attrs.length === 0) {
      return `<g class="mermaid-node mermaid-node--er"><rect class="mermaid-node-shape" x="${fmt(x)}" y="${fmt(y)}" width="${fmt(w)}" height="${fmt(h)}" rx="6" /><text class="mermaid-er-title" x="${fmt(cx)}" y="${fmt(cy)}" text-anchor="middle" dominant-baseline="central">${escapeXml(node.label)}</text></g>`;
    }
    const headerH = 30;
    const attrRows = attrs
      .map(
        (a, idx) =>
          `<text class="mermaid-class-member" x="${fmt(x + 12)}" y="${fmt(y + headerH + 14 + idx * 18)}" dominant-baseline="central">${escapeXml(a)}</text>`
      )
      .join("");
    return `<g class="mermaid-node mermaid-node--er"><rect class="mermaid-node-shape" x="${fmt(x)}" y="${fmt(y)}" width="${fmt(w)}" height="${fmt(h)}" rx="6" /><line class="mermaid-class-divider" x1="${fmt(x)}" y1="${fmt(y + headerH)}" x2="${fmt(x + w)}" y2="${fmt(y + headerH)}" /><text class="mermaid-er-title" x="${fmt(cx)}" y="${fmt(y + headerH / 2)}" text-anchor="middle" dominant-baseline="central">${escapeXml(node.label)}</text>${attrRows}</g>`;
  }

  if (node.shape === "diamond") {
    const pts = `${fmt(cx)},${fmt(y)} ${fmt(x + w)},${fmt(cy)} ${fmt(cx)},${fmt(y + h)} ${fmt(x)},${fmt(cy)}`;
    return `<g class="mermaid-node${variantClass}"><polygon class="mermaid-node-shape" points="${pts}" />${renderMultilineText(lines, cx, cy)}</g>`;
  }

  if (node.shape === "cylinder") {
    const ry = 7;
    const topY = y + ry;
    const botY = y + h - ry;
    const bodyPath = [
      `M ${fmt(x)} ${fmt(topY)}`,
      `L ${fmt(x)} ${fmt(botY)}`,
      `A ${fmt(w / 2)} ${ry} 0 0 0 ${fmt(x + w)} ${fmt(botY)}`,
      `L ${fmt(x + w)} ${fmt(topY)}`,
      `A ${fmt(w / 2)} ${ry} 0 0 0 ${fmt(x)} ${fmt(topY)}`,
      "Z",
    ].join(" ");
    const capEllipse = `<ellipse class="mermaid-cylinder-cap" cx="${fmt(cx)}" cy="${fmt(topY)}" rx="${fmt(w / 2)}" ry="${ry}" />`;
    return `<g class="mermaid-node${variantClass}"><path class="mermaid-node-shape" d="${bodyPath}" />${capEllipse}${renderMultilineText(lines, cx, cy + 3)}</g>`;
  }

  const rx =
    node.shape === "stadium"
      ? Math.min(20, h / 2)
      : node.shape === "state" || node.shape === "round"
        ? 11
        : 6;
  return `<g class="mermaid-node${variantClass}"><rect class="mermaid-node-shape" x="${fmt(x)}" y="${fmt(y)}" width="${fmt(w)}" height="${fmt(h)}" rx="${fmt(rx)}" />${renderMultilineText(lines, cx, cy)}</g>`;
}

/**
 * Renders routed edges and collision-avoided edge label pills for layered graphs.
 */
function renderGraphEdgesSvg(layout, mode = "flowchart") {
  const endpointMap = new Map();
  for (const n of layout.nodes) endpointMap.set(n.id, n);
  for (const sg of layout.subgraphs) {
    if (!endpointMap.has(sg.id)) {
      endpointMap.set(sg.id, { ...sg, shape: "rect" });
    }
  }

  // Count parallel edges between the same unordered pair so bidirectional/multi-edges curve apart cleanly.
  const pairGroups = new Map();
  layout.edges.forEach((edge, idx) => {
    const pairKey =
      edge.from < edge.to
        ? `${edge.from}::${edge.to}`
        : `${edge.to}::${edge.from}`;
    if (!pairGroups.has(pairKey)) pairGroups.set(pairKey, []);
    pairGroups.get(pairKey).push(idx);
  });

  const pathElements = [];
  const labelBoxes = [];
  const labelElements = [];
  const nodeObstacles = layout.nodes.map((n) => ({
    cx: n.x + n.w / 2,
    cy: n.y + n.h / 2,
    w: n.w + 8,
    h: n.h + 8,
  }));
  let bypassCount = 0;

  function overlapsAny(cx, cy, w, h) {
    for (const b of nodeObstacles) {
      if (
        Math.abs(b.cx - cx) < (b.w + w) / 2 &&
        Math.abs(b.cy - cy) < (b.h + h) / 2
      ) {
        return true;
      }
    }
    for (const b of labelBoxes) {
      if (
        Math.abs(b.cx - cx) < (b.w + w) / 2 + 4 &&
        Math.abs(b.cy - cy) < (b.h + h) / 2 + 3
      ) {
        return true;
      }
    }
    return false;
  }

  function placeNonOverlappingLabel(cx, cy, w, h) {
    const clamp = (x, y) => ({
      cx: Math.max(w / 2 + 4, Math.min(layout.width - w / 2 - 4, x)),
      cy: Math.max(h / 2 + 2, Math.min(layout.height - h / 2 - 2, y)),
    });

    const initial = clamp(cx, cy);
    if (!overlapsAny(initial.cx, initial.cy, w, h)) {
      labelBoxes.push({ cx: initial.cx, cy: initial.cy, w, h });
      return initial;
    }

    for (let ring = 1; ring <= 8; ring++) {
      const stepY = ring * (h + 5);
      const stepX = ring * 38;
      const candidates = [
        [0, -stepY],
        [0, stepY],
        [-stepX, 0],
        [stepX, 0],
        [-stepX, -stepY * 0.6],
        [stepX, -stepY * 0.6],
        [-stepX, stepY * 0.6],
        [stepX, stepY * 0.6],
      ];
      for (const [ox, oy] of candidates) {
        const cand = clamp(cx + ox, cy + oy);
        if (!overlapsAny(cand.cx, cand.cy, w, h)) {
          labelBoxes.push({ cx: cand.cx, cy: cand.cy, w, h });
          return cand;
        }
      }
    }

    labelBoxes.push({ cx: initial.cx, cy: initial.cy, w, h });
    return initial;
  }

  layout.edges.forEach((edge, idx) => {
    const src = endpointMap.get(edge.from);
    const dst = endpointMap.get(edge.to);
    if (!src || !dst) return;

    const dashClass =
      edge.lineStyle === "dotted" || edge.dotted ? " mermaid-edge--dotted" : "";

    // Self-loop routing on right edge of node
    if (edge.from === edge.to) {
      const sx = src.x + src.w;
      const sy = src.y + src.h * 0.32;
      const ex = src.x + src.w;
      const ey = src.y + src.h * 0.68;
      const loopOut = 34;
      const d = `M ${fmt(sx)} ${fmt(sy)} C ${fmt(sx + loopOut)} ${fmt(sy - 14)}, ${fmt(ex + loopOut)} ${fmt(ey + 14)}, ${fmt(ex)} ${fmt(ey)}`;
      const arrowSvg =
        edge.arrowEnd !== false
          ? renderArrowhead(ex, ey, Math.PI, "filled")
          : "";
      pathElements.push(
        `<g class="mermaid-edge-group"><path class="mermaid-edge${dashClass}" d="${d}" />${arrowSvg}</g>`
      );

      if (edge.label) {
        const lines = splitLabelLines(edge.label);
        const lw =
          Math.max(
            ...lines.map((l) => measureTextWidth(l, EDGE_LABEL_CHAR_WIDTH))
          ) + 14;
        const lh = lines.length * 15 + 8;
        const lx = sx + loopOut + lw / 2 - 4;
        const ly = (sy + ey) / 2;
        labelElements.push(renderEdgeLabelPill(lines, lx, ly, lw, lh));
      }
      return;
    }

    const pairKey =
      edge.from < edge.to
        ? `${edge.from}::${edge.to}`
        : `${edge.to}::${edge.from}`;
    const siblings = pairGroups.get(pairKey) || [idx];
    const sibIndex = siblings.indexOf(idx);
    let curveOffset =
      siblings.length > 1 ? (sibIndex - (siblings.length - 1) / 2) * 26 : 0;

    const srcCx = src.x + src.w / 2;
    const srcCy = src.y + src.h / 2;
    const dstCx = dst.x + dst.w / 2;
    const dstCy = dst.y + dst.h / 2;

    // Detect intermediate nodes sitting along the straight segment between src and dst so multi-rank edges bow cleanly around them.
    if (Math.abs(curveOffset) < 0.1 && Math.abs(dstCy - srcCy) > 130) {
      const minSegY = Math.min(srcCy, dstCy) + 24;
      const maxSegY = Math.max(srcCy, dstCy) - 24;
      const midLineX = (srcCx + dstCx) / 2;
      const hitsIntermediate = layout.nodes.some((n) => {
        if (n.id === edge.from || n.id === edge.to) return false;
        const ncy = n.y + n.h / 2;
        const ncx = n.x + n.w / 2;
        return (
          ncy > minSegY &&
          ncy < maxSegY &&
          Math.abs(ncx - midLineX) < n.w * 0.75
        );
      });
      if (hitsIntermediate) {
        const sign = bypassCount % 2 === 0 ? 1 : -1;
        const tier = Math.floor(bypassCount / 2);
        bypassCount += 1;
        curveOffset = sign * (95 + tier * 24);
      }
    }

    const p1 = intersectBoxPort(src, dstCx, dstCy);
    const p2 = intersectBoxPort(dst, srcCx, srcCy);

    const dx = p2.x - p1.x;
    const dy = p2.y - p1.y;
    const dist = Math.hypot(dx, dy) || 1;
    const nx = -dy / dist;
    const ny = dx / dist;

    let c1x;
    let c1y;
    let c2x;
    let c2y;

    if (Math.abs(curveOffset) > 0.1) {
      c1x = p1.x + dx * 0.33 + nx * curveOffset;
      c1y = p1.y + dy * 0.33 + ny * curveOffset;
      c2x = p1.x + dx * 0.67 + nx * curveOffset;
      c2y = p1.y + dy * 0.67 + ny * curveOffset;
    } else if (Math.abs(dy) >= Math.abs(dx)) {
      c1x = p1.x;
      c1y = p1.y + dy * 0.45;
      c2x = p2.x;
      c2y = p2.y - dy * 0.45;
    } else {
      c1x = p1.x + dx * 0.45;
      c1y = p1.y;
      c2x = p2.x - dx * 0.45;
      c2y = p2.y;
    }

    const d = `M ${fmt(p1.x)} ${fmt(p1.y)} C ${fmt(c1x)} ${fmt(c1y)}, ${fmt(c2x)} ${fmt(c2y)}, ${fmt(p2.x)} ${fmt(p2.y)}`;

    const markers = [];
    if (mode === "er") {
      const startAngle = Math.atan2(p1.y - c1y, p1.x - c1x);
      const endAngle = Math.atan2(p2.y - c2y, p2.x - c2x);
      markers.push(
        renderErEndpointMarker(p1.x, p1.y, startAngle, edge.leftCard)
      );
      markers.push(
        renderErEndpointMarker(p2.x, p2.y, endAngle, edge.rightCard)
      );
    } else {
      if (edge.arrowStart) {
        const startAngle = Math.atan2(p1.y - c1y, p1.x - c1x);
        markers.push(
          renderArrowhead(
            p1.x,
            p1.y,
            startAngle,
            edge.arrowKindStart || "filled"
          )
        );
      }
      if (edge.arrowEnd !== false) {
        const endAngle = Math.atan2(p2.y - c2y, p2.x - c2x);
        markers.push(
          renderArrowhead(p2.x, p2.y, endAngle, edge.arrowKindEnd || "filled")
        );
      }
    }

    pathElements.push(
      `<g class="mermaid-edge-group"><path class="mermaid-edge${dashClass}" d="${d}" />${markers.join("")}</g>`
    );

    // Optional UML multiplicity badges near endpoints
    if (edge.fromCard) {
      const mx = p1.x + (c1x - p1.x) * 0.28 + nx * 11;
      const my = p1.y + (c1y - p1.y) * 0.28 + ny * 11;
      labelElements.push(
        `<text class="mermaid-cardinality-text" x="${fmt(mx)}" y="${fmt(my)}" text-anchor="middle" dominant-baseline="central">${escapeXml(edge.fromCard)}</text>`
      );
    }
    if (edge.toCard) {
      const mx = p2.x + (c2x - p2.x) * 0.28 + nx * 11;
      const my = p2.y + (c2y - p2.y) * 0.28 + ny * 11;
      labelElements.push(
        `<text class="mermaid-cardinality-text" x="${fmt(mx)}" y="${fmt(my)}" text-anchor="middle" dominant-baseline="central">${escapeXml(edge.toCard)}</text>`
      );
    }

    if (edge.label) {
      const midX = 0.125 * p1.x + 0.375 * c1x + 0.375 * c2x + 0.125 * p2.x;
      const midY = 0.125 * p1.y + 0.375 * c1y + 0.375 * c2y + 0.125 * p2.y;
      const lines = splitLabelLines(edge.label);
      const lw =
        Math.max(
          ...lines.map((l) => measureTextWidth(l, EDGE_LABEL_CHAR_WIDTH))
        ) + 14;
      const lh = lines.length * 15 + 6;
      const placed = placeNonOverlappingLabel(midX, midY, lw, lh);
      labelElements.push(
        renderEdgeLabelPill(lines, placed.cx, placed.cy, lw, lh)
      );
    }
  });

  return {
    pathsSvg: pathElements.join(""),
    labelsSvg: labelElements.join(""),
  };
}

function renderEdgeLabelPill(lines, cx, cy, w, h) {
  const rx = 4;
  const x = cx - w / 2;
  const y = cy - h / 2;
  return `<g class="mermaid-edge-label"><rect class="mermaid-edge-label-bg" x="${fmt(x)}" y="${fmt(y)}" width="${fmt(w)}" height="${fmt(h)}" rx="${rx}" />${renderMultilineText(lines, cx, cy, "mermaid-edge-label-text", 15)}</g>`;
}

function renderSubgraphsSvg(subgraphs) {
  return subgraphs
    .map(
      (sg) =>
        `<g class="mermaid-subgraph"><rect class="mermaid-subgraph-box" x="${fmt(sg.x)}" y="${fmt(sg.y)}" width="${fmt(sg.w)}" height="${fmt(sg.h)}" rx="8" /><text class="mermaid-subgraph-title" x="${fmt(sg.x + 14)}" y="${fmt(sg.y + 18)}" dominant-baseline="central">${escapeXml(decodeMermaidEntities(sg.title))}</text></g>`
    )
    .join("");
}

// ============================================================================
// GRAMMAR-SPECIFIC SVG RENDERERS
// ============================================================================

function compileFlowchartSvg(ast) {
  const layout = layoutLayeredGraph({
    direction: ast.direction,
    nodes: ast.nodes,
    edges: ast.edges,
    subgraphs: ast.subgraphs,
    maxPerRank: 5,
    rankGap: 66,
    nodeGap: 26,
  });

  const subgraphsSvg = renderSubgraphsSvg(layout.subgraphs);
  const { pathsSvg, labelsSvg } = renderGraphEdgesSvg(layout, "flowchart");
  const nodesSvg = layout.nodes.map(renderGraphNodeSvg).join("");
  const summary =
    ast.subgraphs.length > 0
      ? `Flowchart diagram (${ast.subgraphs
          .map((s) => s.title)
          .slice(0, 3)
          .join(", ")})`
      : `Flowchart diagram with ${ast.nodes.length} nodes`;

  return wrapSvgDocument({
    type: "flowchart",
    width: layout.width,
    height: layout.height,
    title: summary,
    body: `${subgraphsSvg}${pathsSvg}${nodesSvg}${labelsSvg}`,
  });
}

function compileStateSvg(ast) {
  const graphNodes = [];
  const graphEdges = [];
  let hasStart = false;
  let hasEnd = false;

  for (const t of ast.transitions) {
    if (t.from === "[*]") hasStart = true;
    if (t.to === "[*]") hasEnd = true;
  }

  if (hasStart) {
    graphNodes.push({
      id: "__state_start__",
      label: "",
      shape: "start",
      subgraphId: null,
      variant: "default",
      order: -1,
    });
  }

  for (const st of ast.states) {
    graphNodes.push({
      id: st.id,
      label: st.label,
      shape: "state",
      subgraphId: null,
      variant: "default",
      order: st.order,
    });
  }

  if (hasEnd) {
    graphNodes.push({
      id: "__state_end__",
      label: "",
      shape: "end",
      subgraphId: null,
      variant: "default",
      order: 9999,
    });
  }

  for (const t of ast.transitions) {
    graphEdges.push({
      from: t.from === "[*]" ? "__state_start__" : t.from,
      to: t.to === "[*]" ? "__state_end__" : t.to,
      label: t.label,
      lineStyle: "solid",
      arrowStart: false,
      arrowEnd: true,
    });
  }

  const layout = layoutLayeredGraph({
    direction: ast.direction || "TD",
    nodes: graphNodes,
    edges: graphEdges,
    subgraphs: [],
    maxPerRank: 4,
    rankGap: 82,
    nodeGap: 44,
    sideMargin: 130,
  });

  const { pathsSvg, labelsSvg } = renderGraphEdgesSvg(layout, "state");
  const nodesSvg = layout.nodes.map(renderGraphNodeSvg).join("");
  const summary = `State diagram (${ast.states
    .map((s) => s.id)
    .slice(0, 4)
    .join(", ")})`;

  return wrapSvgDocument({
    type: "state",
    width: layout.width,
    height: layout.height,
    title: summary,
    body: `${pathsSvg}${nodesSvg}${labelsSvg}`,
  });
}

function compileClassSvg(ast) {
  const graphNodes = ast.classes.map((cls) => ({
    id: cls.id,
    label: cls.id,
    members: cls.members,
    shape: "classBox",
    subgraphId: null,
    variant: "default",
    order: cls.order,
  }));

  const graphEdges = ast.relations.map((rel) => {
    const dotted = rel.arrow.includes("..");
    const inheritStart = rel.arrow === "<|--" || rel.arrow === "<|..";
    const inheritEnd = rel.arrow === "--|>" || rel.arrow === "..|>";
    return {
      from: rel.from,
      to: rel.to,
      fromCard: rel.fromCard,
      toCard: rel.toCard,
      label: rel.label,
      lineStyle: dotted ? "dotted" : "solid",
      arrowStart: inheritStart,
      arrowEnd:
        inheritEnd ||
        rel.arrow === "-->" ||
        rel.arrow === "..>" ||
        (!inheritStart && rel.arrow !== "--" && rel.arrow !== ".."),
      arrowKindStart: inheritStart ? "inheritance" : "filled",
      arrowKindEnd: inheritEnd ? "inheritance" : "filled",
    };
  });

  const layout = layoutLayeredGraph({
    direction: "TD",
    nodes: graphNodes,
    edges: graphEdges,
    subgraphs: [],
    maxPerRank: 4,
    rankGap: 76,
    nodeGap: 36,
  });

  const { pathsSvg, labelsSvg } = renderGraphEdgesSvg(layout, "class");
  const nodesSvg = layout.nodes.map(renderGraphNodeSvg).join("");
  const summary = `Class diagram (${ast.classes
    .map((c) => c.id)
    .slice(0, 4)
    .join(", ")})`;

  return wrapSvgDocument({
    type: "class",
    width: layout.width,
    height: layout.height,
    title: summary,
    body: `${pathsSvg}${nodesSvg}${labelsSvg}`,
  });
}

function compileErSvg(ast) {
  const graphNodes = ast.entities.map((ent) => ({
    id: ent.id,
    label: ent.id,
    attributes: ent.attributes,
    shape: "erBox",
    subgraphId: null,
    variant: "default",
    order: ent.order,
  }));

  const graphEdges = ast.relations.map((rel) => ({
    from: rel.from,
    to: rel.to,
    leftCard: rel.leftCard,
    rightCard: rel.rightCard,
    dotted: rel.dotted,
    lineStyle: rel.dotted ? "dotted" : "solid",
    label: rel.label,
    arrowStart: false,
    arrowEnd: false,
  }));

  const layout = layoutLayeredGraph({
    direction: "TD",
    nodes: graphNodes,
    edges: graphEdges,
    subgraphs: [],
    maxPerRank: 4,
    rankGap: 72,
    nodeGap: 34,
  });

  const { pathsSvg, labelsSvg } = renderGraphEdgesSvg(layout, "er");
  const nodesSvg = layout.nodes.map(renderGraphNodeSvg).join("");
  const summary = `Entity-relationship diagram (${ast.entities
    .map((e) => e.id)
    .slice(0, 4)
    .join(", ")})`;

  return wrapSvgDocument({
    type: "er",
    width: layout.width,
    height: layout.height,
    title: summary,
    body: `${pathsSvg}${nodesSvg}${labelsSvg}`,
  });
}

function compileSequenceSvg(ast) {
  const participants = ast.participants;
  const n = participants.length;
  const boxH = 40;
  const padX = 28;
  const topY = ast.title ? 46 : 20;

  const boxWidths = participants.map((p) => {
    const lines = splitLabelLines(p.label);
    const maxW = Math.max(
      ...lines.map((l) => measureTextWidth(l, FONT_CHAR_WIDTH))
    );
    return Math.max(124, maxW + 30);
  });

  // Compute minimum center-to-center spacing between adjacent participants.
  const gaps = new Array(Math.max(0, n - 1)).fill(170);
  for (let i = 0; i < n - 1; i++) {
    gaps[i] = Math.max(170, (boxWidths[i] + boxWidths[i + 1]) / 2 + 36);
  }

  const indexById = new Map(participants.map((p, i) => [p.id, i]));
  for (const msg of ast.messages) {
    const iA = indexById.get(msg.from) ?? 0;
    const iB = indexById.get(msg.to) ?? 0;
    if (iA === iB) continue;
    const lo = Math.min(iA, iB);
    const hi = Math.max(iA, iB);
    const neededSpan = measureTextWidth(msg.text, EDGE_LABEL_CHAR_WIDTH) + 44;
    let currentSpan = 0;
    for (let k = lo; k < hi; k++) currentSpan += gaps[k];
    if (neededSpan > currentSpan) {
      const addEach = (neededSpan - currentSpan) / (hi - lo);
      for (let k = lo; k < hi; k++) gaps[k] += addEach;
    }
  }

  const centers = [];
  let cxCursor = padX + boxWidths[0] / 2;
  centers.push(cxCursor);
  for (let i = 1; i < n; i++) {
    cxCursor += gaps[i - 1];
    centers.push(cxCursor);
  }

  // Compute message Y positions and right-side extent (for self-messages).
  let yCursor = topY + boxH + 34;
  let maxRightX = centers[n - 1] + boxWidths[n - 1] / 2 + padX;
  const msgLayouts = [];

  for (const msg of ast.messages) {
    const fromIdx = indexById.get(msg.from) ?? 0;
    const toIdx = indexById.get(msg.to) ?? 0;
    const isSelf = fromIdx === toIdx;
    const msgLines = splitLabelLines(msg.text);
    const labelW = Math.max(
      ...msgLines.map((l) => measureTextWidth(l, EDGE_LABEL_CHAR_WIDTH + 0.5))
    );

    if (isSelf) {
      const loopW = 40;
      const loopH = 24;
      const rightExtent = centers[fromIdx] + loopW + 18 + labelW + 44;
      maxRightX = Math.max(maxRightX, rightExtent);
      msgLayouts.push({
        ...msg,
        isSelf: true,
        x1: centers[fromIdx],
        x2: centers[toIdx],
        y: yCursor,
        loopW,
        loopH,
        lines: msgLines,
        labelW,
      });
      yCursor += loopH + Math.max(28, msgLines.length * 16 + 14);
    } else {
      msgLayouts.push({
        ...msg,
        isSelf: false,
        x1: centers[fromIdx],
        x2: centers[toIdx],
        y: yCursor + msgLines.length * 15,
        lines: msgLines,
        labelW,
      });
      yCursor += msgLines.length * 15 + 34;
    }
  }

  const bottomBoxY = yCursor + 8;
  const totalHeight = Math.ceil(bottomBoxY + boxH + 20);
  const totalWidth = Math.ceil(maxRightX);

  const svgParts = [];
  if (ast.title) {
    svgParts.push(
      `<text class="mermaid-diagram-title" x="${fmt(totalWidth / 2)}" y="24" text-anchor="middle" dominant-baseline="central">${escapeXml(ast.title)}</text>`
    );
  }

  // Lifelines first (underneath boxes and message labels)
  for (let i = 0; i < n; i++) {
    svgParts.push(
      `<line class="mermaid-seq-lifeline" x1="${fmt(centers[i])}" y1="${fmt(topY + boxH)}" x2="${fmt(centers[i])}" y2="${fmt(bottomBoxY)}" />`
    );
  }

  // Top & bottom actor header cards
  for (let i = 0; i < n; i++) {
    const p = participants[i];
    const w = boxWidths[i];
    const bx = centers[i] - w / 2;
    const lines = splitLabelLines(p.label);
    svgParts.push(
      `<g class="mermaid-node mermaid-seq-actor"><rect class="mermaid-node-shape" x="${fmt(bx)}" y="${fmt(topY)}" width="${fmt(w)}" height="${boxH}" rx="6" />${renderMultilineText(lines, centers[i], topY + boxH / 2)}</g>`
    );
    svgParts.push(
      `<g class="mermaid-node mermaid-seq-actor"><rect class="mermaid-node-shape" x="${fmt(bx)}" y="${fmt(bottomBoxY)}" width="${fmt(w)}" height="${boxH}" rx="6" />${renderMultilineText(lines, centers[i], bottomBoxY + boxH / 2)}</g>`
    );
  }

  // Messages
  for (const m of msgLayouts) {
    const dashClass = m.dotted ? " mermaid-edge--dotted" : "";
    const arrowKind = m.arrow.endsWith(")") ? "open" : "filled";

    if (m.isSelf) {
      const sx = m.x1;
      const sy = m.y;
      const ey = m.y + m.loopH;
      const rx = sx + m.loopW;
      const d = `M ${fmt(sx)} ${fmt(sy)} L ${fmt(rx)} ${fmt(sy)} L ${fmt(rx)} ${fmt(ey)} L ${fmt(sx + 2)} ${fmt(ey)}`;
      const head = renderArrowhead(sx + 2, ey, Math.PI, arrowKind);
      const labelX = rx + 10;
      const labelCy = (sy + ey) / 2;
      const textSvg = m.lines
        .map(
          (line, idx) =>
            `<text class="mermaid-seq-msg-text" x="${fmt(labelX)}" y="${fmt(labelCy + (idx - (m.lines.length - 1) / 2) * 15)}" dominant-baseline="central">${escapeXml(line)}</text>`
        )
        .join("");
      svgParts.push(
        `<g class="mermaid-seq-message"><path class="mermaid-edge${dashClass}" d="${d}" />${head}${textSvg}</g>`
      );
    } else {
      const dir = m.x2 > m.x1 ? 1 : -1;
      const tipX = m.x2 - dir * 2;
      const angle = dir > 0 ? 0 : Math.PI;
      const head = renderArrowhead(tipX, m.y, angle, arrowKind);
      const midX = (m.x1 + m.x2) / 2;
      const pillW = m.labelW + 12;
      const pillH = m.lines.length * 15 + 4;
      const pillY = m.y - pillH / 2 - 11;
      svgParts.push(
        `<g class="mermaid-seq-message"><line class="mermaid-edge${dashClass}" x1="${fmt(m.x1)}" y1="${fmt(m.y)}" x2="${fmt(tipX)}" y2="${fmt(m.y)}" />${head}${renderEdgeLabelPill(m.lines, midX, pillY, pillW, pillH)}</g>`
      );
    }
  }

  const summary =
    ast.title ||
    `Sequence diagram (${participants.map((p) => p.label).join(", ")})`;

  return wrapSvgDocument({
    type: "sequence",
    width: totalWidth,
    height: totalHeight,
    title: summary,
    body: svgParts.join(""),
  });
}

function compileGanttSvg(ast) {
  const minMs = Math.min(...ast.tasks.map((t) => t.startMs));
  const maxMs = Math.max(...ast.tasks.map((t) => t.endMs));
  const spanMs = Math.max(DAY_MS * 7, maxMs - minMs);

  const maxTaskLabelW = Math.max(
    180,
    ...ast.tasks.map((t) => measureTextWidth(t.label, FONT_CHAR_WIDTH) + 28)
  );
  const labelColW = Math.min(370, maxTaskLabelW);
  const chartW = 560;
  const padRight = 28;
  const padLeft = 18;
  const totalWidth = padLeft + labelColW + chartW + padRight;

  const titleH = ast.title ? 38 : 12;
  const axisH = 28;
  const headerBottomY = titleH + axisH;

  // Build rows with section headers + task rows.
  const rows = [];
  let lastSection = null;
  for (const task of ast.tasks) {
    if (task.section !== lastSection) {
      rows.push({ kind: "section", label: task.section, h: 28 });
      lastSection = task.section;
    }
    rows.push({ kind: "task", task, h: 30 });
  }

  const bodyH = rows.reduce((s, r) => s + r.h, 0);
  const totalHeight = headerBottomY + bodyH + 22;
  const chartX = padLeft + labelColW;

  const xForMs = (ms) => chartX + ((ms - minMs) / spanMs) * chartW;

  const parts = [];
  if (ast.title) {
    parts.push(
      `<text class="mermaid-diagram-title" x="${fmt(totalWidth / 2)}" y="22" text-anchor="middle" dominant-baseline="central">${escapeXml(ast.title)}</text>`
    );
  }

  // Generate monthly calendar ticks across [minMs, maxMs].
  const startDate = new Date(minMs);
  let tickYear = startDate.getUTCFullYear();
  let tickMonth = startDate.getUTCMonth();
  const ticks = [];
  for (let guard = 0; guard < 48; guard++) {
    const tickMs = Date.UTC(tickYear, tickMonth, 1);
    if (tickMs > maxMs + 5 * DAY_MS) break;
    if (tickMs >= minMs - 5 * DAY_MS) {
      const clampedMs = Math.max(minMs, Math.min(maxMs, tickMs));
      const label = `${tickYear}-${String(tickMonth + 1).padStart(2, "0")}`;
      ticks.push({ x: xForMs(clampedMs), label });
    }
    tickMonth += 1;
    if (tickMonth >= 12) {
      tickMonth = 0;
      tickYear += 1;
    }
  }
  if (ticks.length === 0) {
    ticks.push({
      x: chartX,
      label: new Date(minMs).toISOString().slice(0, 10),
    });
  }

  // Chart frame background
  parts.push(
    `<rect class="mermaid-gantt-frame" x="${fmt(padLeft)}" y="${fmt(headerBottomY)}" width="${fmt(labelColW + chartW)}" height="${fmt(bodyH)}" rx="6" />`
  );

  // Row backgrounds & task bars
  let rowY = headerBottomY;
  let sectionIdx = 0;
  for (const row of rows) {
    if (row.kind === "section") {
      sectionIdx += 1;
      parts.push(
        `<rect class="mermaid-gantt-section-band" x="${fmt(padLeft + 1)}" y="${fmt(rowY)}" width="${fmt(labelColW + chartW - 2)}" height="${row.h}" />`
      );
      parts.push(
        `<text class="mermaid-gantt-section-title" x="${fmt(padLeft + 12)}" y="${fmt(rowY + row.h / 2)}" dominant-baseline="central">${escapeXml(row.label)}</text>`
      );
    } else if (sectionIdx % 2 === 0) {
      parts.push(
        `<rect class="mermaid-gantt-alt-row" x="${fmt(padLeft + 1)}" y="${fmt(rowY)}" width="${fmt(labelColW + chartW - 2)}" height="${row.h}" />`
      );
    }
    rowY += row.h;
  }

  // Vertical month gridlines & axis labels
  parts.push(
    `<line class="mermaid-gantt-divider" x1="${fmt(chartX)}" y1="${fmt(titleH + 6)}" x2="${fmt(chartX)}" y2="${fmt(headerBottomY + bodyH)}" />`
  );
  for (const tick of ticks) {
    parts.push(
      `<line class="mermaid-gantt-gridline" x1="${fmt(tick.x)}" y1="${fmt(headerBottomY)}" x2="${fmt(tick.x)}" y2="${fmt(headerBottomY + bodyH)}" />`
    );
    parts.push(
      `<text class="mermaid-gantt-tick-text" x="${fmt(tick.x)}" y="${fmt(titleH + axisH / 2)}" text-anchor="middle" dominant-baseline="central">${escapeXml(tick.label)}</text>`
    );
  }

  // Task labels & bars (drawn over gridlines so bars look crisp)
  rowY = headerBottomY;
  for (const row of rows) {
    if (row.kind === "task") {
      const { task } = row;
      const bx1 = xForMs(task.startMs);
      const bx2 = xForMs(task.endMs);
      const bw = Math.max(14, bx2 - bx1);
      const bh = 18;
      const by = rowY + (row.h - bh) / 2;
      const barClass =
        task.status === "active"
          ? "mermaid-gantt-bar mermaid-gantt-bar--active"
          : task.status === "crit"
            ? "mermaid-gantt-bar mermaid-gantt-bar--crit"
            : "mermaid-gantt-bar";
      parts.push(
        `<text class="mermaid-gantt-task-label" x="${fmt(padLeft + 14)}" y="${fmt(rowY + row.h / 2)}" dominant-baseline="central">${escapeXml(task.label)}</text>`
      );
      parts.push(
        `<rect class="${barClass}" x="${fmt(bx1)}" y="${fmt(by)}" width="${fmt(bw)}" height="${bh}" rx="4" />`
      );
    }
    rowY += row.h;
  }

  const summary = ast.title || `Gantt chart with ${ast.tasks.length} tasks`;
  return wrapSvgDocument({
    type: "gantt",
    width: totalWidth,
    height: totalHeight,
    title: summary,
    body: parts.join(""),
  });
}

function wrapSvgDocument({ type, width, height, title, body }) {
  const safeTitle = escapeXml(decodeMermaidEntities(title));
  return `<svg xmlns="http://www.w3.org/2000/svg" role="img" aria-label="${safeTitle}" viewBox="0 0 ${width} ${height}" width="${width}" height="${height}" class="mermaid-svg mermaid-svg--${type}"><title>${safeTitle}</title>${body}</svg>`;
}

/**
 * Compiles a Mermaid diagram string into static `<svg role="img">` markup.
 * @param {string} source
 * @returns {string}
 */
export function compileMermaidToSvg(source) {
  const ast = parseMermaidDiagram(source);
  switch (ast.type) {
    case "flowchart":
      return compileFlowchartSvg(ast);
    case "sequenceDiagram":
      return compileSequenceSvg(ast);
    case "stateDiagram":
      return compileStateSvg(ast);
    case "classDiagram":
      return compileClassSvg(ast);
    case "gantt":
      return compileGanttSvg(ast);
    case "erDiagram":
      return compileErSvg(ast);
    default:
      throw new Error(`Unsupported Mermaid AST type '${ast.type}'`);
  }
}
