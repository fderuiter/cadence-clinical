/**
 * Build-time AST linter and fallback token scanner to check for duplicate field
 * identifiers in clinical store configuration.
 */
const fs = require("fs");
const path = require("path");

let ts = null;
try {
  ts = require("typescript");
} catch (err) {
  if (
    !err ||
    (err.code !== "MODULE_NOT_FOUND" && err.code !== "ERR_REQUIRE_ESM")
  ) {
    throw err;
  }
}

const SINGLE_CHAR_ESCAPES = {
  b: "\b",
  f: "\f",
  n: "\n",
  r: "\r",
  t: "\t",
  v: "\v",
  "'": "'",
  '"': '"',
  "`": "`",
  "\\": "\\",
};

function decodeUnicodeEscape(code, uIndex) {
  const len = code.length;
  if (code[uIndex + 1] === "{") {
    const closeIdx = code.indexOf("}", uIndex + 2);
    const hex = closeIdx === -1 ? "" : code.slice(uIndex + 2, closeIdx);
    if (!/^[0-9A-Fa-f]+$/.test(hex)) {
      throw new SyntaxError("Invalid Unicode escape sequence.");
    }
    const codePoint = parseInt(hex, 16);
    if (codePoint > 0x10ffff) {
      throw new SyntaxError("Undefined Unicode code-point.");
    }
    return { text: String.fromCodePoint(codePoint), nextIndex: closeIdx + 1 };
  }

  if (uIndex + 5 > len) {
    throw new SyntaxError("Invalid Unicode escape sequence.");
  }
  const hex = code.slice(uIndex + 1, uIndex + 5);
  if (!/^[0-9A-Fa-f]{4}$/.test(hex)) {
    throw new SyntaxError("Invalid Unicode escape sequence.");
  }
  return {
    text: String.fromCharCode(parseInt(hex, 16)),
    nextIndex: uIndex + 5,
  };
}

function decodeStringEscape(code, slashIndex) {
  const nextIndex = slashIndex + 1;
  if (nextIndex >= code.length) {
    throw new SyntaxError("Unterminated string escape sequence.");
  }

  const esc = code[nextIndex];
  if (esc === "\r") {
    return {
      text: "",
      nextIndex: code[nextIndex + 1] === "\n" ? nextIndex + 2 : nextIndex + 1,
    };
  }
  if (esc === "\n" || esc === "\u2028" || esc === "\u2029") {
    return { text: "", nextIndex: nextIndex + 1 };
  }
  if (Object.prototype.hasOwnProperty.call(SINGLE_CHAR_ESCAPES, esc)) {
    return { text: SINGLE_CHAR_ESCAPES[esc], nextIndex: nextIndex + 1 };
  }
  if (esc === "0" && !/[0-9]/.test(code[nextIndex + 1] || "")) {
    return { text: "\0", nextIndex: nextIndex + 1 };
  }
  if (/[0-9]/.test(esc)) {
    throw new SyntaxError("Octal escape sequences are not allowed.");
  }
  if (esc === "x") {
    const hex = code.slice(nextIndex + 1, nextIndex + 3);
    if (!/^[0-9A-Fa-f]{2}$/.test(hex)) {
      throw new SyntaxError("Invalid hexadecimal escape sequence.");
    }
    return {
      text: String.fromCharCode(parseInt(hex, 16)),
      nextIndex: nextIndex + 3,
    };
  }
  if (esc === "u") {
    return decodeUnicodeEscape(code, nextIndex);
  }
  return { text: esc, nextIndex: nextIndex + 1 };
}

function tokenizeJsModule(code) {
  const tokens = [];
  let i = 0;
  const len = code.length;

  while (i < len) {
    const ch = code[i];

    if (/\s/.test(ch)) {
      i += 1;
      continue;
    }

    if (ch === "/" && code[i + 1] === "/") {
      i += 2;
      while (i < len && code[i] !== "\n" && code[i] !== "\r") {
        i += 1;
      }
      continue;
    }

    if (ch === "/" && code[i + 1] === "*") {
      i += 2;
      while (i < len && !(code[i] === "*" && code[i + 1] === "/")) {
        i += 1;
      }
      i += 2;
      continue;
    }

    if (ch === '"' || ch === "'") {
      const quote = ch;
      i += 1;
      let value = "";
      while (i < len && code[i] !== quote) {
        if (code[i] === "\n" || code[i] === "\r") {
          throw new SyntaxError("Unterminated string literal.");
        }
        if (code[i] === "\\") {
          const decoded = decodeStringEscape(code, i);
          value += decoded.text;
          i = decoded.nextIndex;
        } else {
          value += code[i];
          i += 1;
        }
      }
      if (i >= len) {
        throw new SyntaxError("Unterminated string literal.");
      }
      i += 1;
      tokens.push({ type: "string", value });
      continue;
    }

    if (ch === "`") {
      i += 1;
      let templateDepth = 0;
      let hasSubstitution = false;
      let value = "";
      let closed = false;
      while (i < len) {
        if (templateDepth === 0) {
          if (code[i] === "\\") {
            const decoded = decodeStringEscape(code, i);
            value += decoded.text;
            i = decoded.nextIndex;
            continue;
          }
          if (code[i] === "`") {
            i += 1;
            closed = true;
            break;
          }
          if (code[i] === "$" && code[i + 1] === "{") {
            hasSubstitution = true;
            templateDepth = 1;
            i += 2;
            continue;
          }
          if (code[i] === "\r") {
            value += "\n";
            i += code[i + 1] === "\n" ? 2 : 1;
            continue;
          }
          value += code[i];
          i += 1;
          continue;
        }

        if (code[i] === "\\") {
          i += 2;
          continue;
        }
        if (code[i] === "$" && code[i + 1] === "{") {
          templateDepth += 1;
          i += 2;
          continue;
        }
        if (code[i] === "{") {
          templateDepth += 1;
        } else if (code[i] === "}") {
          templateDepth -= 1;
        }
        i += 1;
      }
      if (!closed) {
        throw new SyntaxError("Unterminated template literal.");
      }
      tokens.push(
        hasSubstitution ? { type: "template" } : { type: "string", value }
      );
      continue;
    }

    if (/[A-Za-z_$]/.test(ch) || (ch === "\\" && code[i + 1] === "u")) {
      let ident = "";
      while (i < len) {
        if (/[A-Za-z0-9_$]/.test(code[i])) {
          ident += code[i];
          i += 1;
        } else if (code[i] === "\\" && code[i + 1] === "u") {
          const decoded = decodeUnicodeEscape(code, i + 1);
          ident += decoded.text;
          i = decoded.nextIndex;
        } else {
          break;
        }
      }
      tokens.push({ type: "ident", value: ident });
      continue;
    }

    if ("{}[]:,()".includes(ch)) {
      tokens.push({ type: "punct", value: ch });
      i += 1;
      continue;
    }

    tokens.push({ type: "other", value: ch });
    i += 1;
  }

  return tokens;
}

function checkDuplicatesWithFallback(code, filePath) {
  const tokens = tokenizeJsModule(code);
  let arrayStart = -1;

  for (let idx = 0; idx + 2 < tokens.length; idx += 1) {
    const keyTok = tokens[idx];
    const colonTok = tokens[idx + 1];
    const openTok = tokens[idx + 2];
    if (
      (keyTok.type === "ident" || keyTok.type === "string") &&
      keyTok.value === "ecrfFields" &&
      colonTok.type === "punct" &&
      colonTok.value === ":" &&
      openTok.type === "punct" &&
      openTok.value === "["
    ) {
      arrayStart = idx + 2;
      break;
    }
  }

  if (arrayStart === -1) {
    console.error(
      "[-] Could not find 'ecrfFields' array in the AST of " + filePath
    );
    process.exit(1);
  }

  const ids = [];
  const duplicates = [];
  let bracketDepth = 0;
  let braceDepth = 0;
  let currentElementId = null;
  let expectingPropertyKey = false;

  for (let idx = arrayStart; idx < tokens.length; idx += 1) {
    const tok = tokens[idx];
    if (tok.type === "punct") {
      if (tok.value === "[" && expectingPropertyKey) {
        const innerKey = tokens[idx + 1];
        const closeBracket = tokens[idx + 2];
        const nextColon = tokens[idx + 3];
        const nextValue = tokens[idx + 4];
        expectingPropertyKey = false;
        if (
          innerKey &&
          innerKey.type === "string" &&
          innerKey.value === "id" &&
          closeBracket &&
          closeBracket.type === "punct" &&
          closeBracket.value === "]" &&
          nextColon &&
          nextColon.type === "punct" &&
          nextColon.value === ":" &&
          nextValue &&
          nextValue.type === "string"
        ) {
          currentElementId = nextValue.value;
          idx += 4;
          continue;
        }
      }
      if (tok.value === "[") {
        bracketDepth += 1;
        expectingPropertyKey = false;
        continue;
      }
      if (tok.value === "]") {
        bracketDepth -= 1;
        expectingPropertyKey = false;
        if (bracketDepth === 0) {
          break;
        }
        continue;
      }
      if (tok.value === "{") {
        braceDepth += 1;
        if (bracketDepth === 1 && braceDepth === 1) {
          currentElementId = null;
          expectingPropertyKey = true;
        } else {
          expectingPropertyKey = false;
        }
        continue;
      }
      if (tok.value === "}") {
        if (bracketDepth === 1 && braceDepth === 1) {
          if (currentElementId) {
            if (ids.includes(currentElementId)) {
              duplicates.push(currentElementId);
            } else {
              ids.push(currentElementId);
            }
          }
          currentElementId = null;
        }
        braceDepth -= 1;
        expectingPropertyKey = false;
        continue;
      }
      if (tok.value === "," && bracketDepth === 1 && braceDepth === 1) {
        expectingPropertyKey = true;
        continue;
      }
    }

    if (
      bracketDepth === 1 &&
      braceDepth === 1 &&
      expectingPropertyKey &&
      (tok.type === "ident" || tok.type === "string")
    ) {
      expectingPropertyKey = false;
      const nextColon = tokens[idx + 1];
      let valueIdx = idx + 2;
      while (
        tokens[valueIdx] &&
        tokens[valueIdx].type === "punct" &&
        tokens[valueIdx].value === "("
      ) {
        valueIdx += 1;
      }
      const nextValue = tokens[valueIdx];
      if (
        tok.value === "id" &&
        nextColon &&
        nextColon.type === "punct" &&
        nextColon.value === ":" &&
        nextValue &&
        nextValue.type === "string"
      ) {
        currentElementId = nextValue.value;
      }
    } else if (bracketDepth === 1 && braceDepth === 1) {
      expectingPropertyKey = false;
    }
  }

  return { ids, duplicates };
}

function unwrapTypeScriptExpression(node) {
  let current = node;
  while (
    current &&
    (ts.isParenthesizedExpression(current) ||
      ts.isAsExpression(current) ||
      ts.isSatisfiesExpression(current) ||
      ts.isTypeAssertionExpression(current) ||
      ts.isNonNullExpression(current))
  ) {
    current = current.expression;
  }
  return current;
}

function getTypeScriptPropertyName(nameNode) {
  if (!nameNode) return null;
  if (
    ts.isIdentifier(nameNode) ||
    ts.isStringLiteral(nameNode) ||
    ts.isNoSubstitutionTemplateLiteral(nameNode)
  ) {
    return nameNode.text;
  }
  if (ts.isComputedPropertyName(nameNode)) {
    const expr = unwrapTypeScriptExpression(nameNode.expression);
    if (
      expr &&
      (ts.isStringLiteral(expr) || ts.isNoSubstitutionTemplateLiteral(expr))
    ) {
      return expr.text;
    }
  }
  return null;
}

function checkDuplicatesWithTypeScript(code, filePath) {
  const scriptKind = filePath.endsWith(".tsx")
    ? ts.ScriptKind.TSX
    : filePath.endsWith(".jsx")
      ? ts.ScriptKind.JSX
      : ts.ScriptKind.TS;
  const sourceFile = ts.createSourceFile(
    filePath,
    code,
    ts.ScriptTarget.Latest,
    false,
    scriptKind
  );

  if (
    Array.isArray(sourceFile.parseDiagnostics) &&
    sourceFile.parseDiagnostics.length > 0
  ) {
    const firstDiag = sourceFile.parseDiagnostics[0];
    const message = ts.flattenDiagnosticMessageText(
      firstDiag.messageText,
      "\n"
    );
    throw new SyntaxError(message);
  }

  let ecrfFieldsArray = null;
  function findEcrfFields(node) {
    if (ecrfFieldsArray) return;
    if (ts.isPropertyAssignment(node)) {
      const propName = getTypeScriptPropertyName(node.name);
      const init = unwrapTypeScriptExpression(node.initializer);
      if (
        propName === "ecrfFields" &&
        init &&
        ts.isArrayLiteralExpression(init)
      ) {
        ecrfFieldsArray = init;
        return;
      }
    }
    ts.forEachChild(node, findEcrfFields);
  }

  findEcrfFields(sourceFile);

  if (!ecrfFieldsArray) {
    console.error(
      "[-] Could not find 'ecrfFields' array in the AST of " + filePath
    );
    process.exit(1);
  }

  const ids = [];
  const duplicates = [];

  for (const rawElement of ecrfFieldsArray.elements) {
    const element = unwrapTypeScriptExpression(rawElement);
    if (!element || !ts.isObjectLiteralExpression(element)) {
      continue;
    }

    let idValue = null;
    for (const prop of element.properties) {
      if (
        ts.isPropertyAssignment(prop) &&
        getTypeScriptPropertyName(prop.name) === "id"
      ) {
        const valNode = unwrapTypeScriptExpression(prop.initializer);
        if (
          valNode &&
          (ts.isStringLiteral(valNode) ||
            ts.isNoSubstitutionTemplateLiteral(valNode))
        ) {
          idValue = valNode.text;
        }
      }
    }

    if (idValue) {
      if (ids.includes(idValue)) {
        duplicates.push(idValue);
      } else {
        ids.push(idValue);
      }
    }
  }

  return { ids, duplicates };
}

function checkDuplicates(filePath) {
  const code = fs.readFileSync(filePath, "utf8");
  if (!ts) {
    return checkDuplicatesWithFallback(code, filePath);
  }
  return checkDuplicatesWithTypeScript(code, filePath);
}

function main() {
  const defaultPath = path.resolve(
    __dirname,
    "../apps/web/src/stores/demo/clinicalEcrf.ts"
  );
  const filePath = process.argv[2]
    ? path.resolve(process.argv[2])
    : defaultPath;

  console.log(`[*] Parsing and linting ecrfFields in: ${filePath}`);
  try {
    const { ids, duplicates } = checkDuplicates(filePath);
    if (duplicates.length > 0) {
      console.error(
        `[!] Build Failure: Duplicate eCRF field identifiers detected: ${JSON.stringify(duplicates)}`
      );
      process.exit(1);
    }
    console.log(
      `[+] Success: Checked ${ids.length} eCRF fields. No duplicate identifiers detected.`
    );
    process.exit(0);
  } catch (err) {
    console.error(
      `[-] Error running check_duplicate_identifiers:`,
      err.message
    );
    process.exit(1);
  }
}

if (require.main === module) {
  main();
}

module.exports = { checkDuplicates, checkDuplicatesWithFallback };
