#!/usr/bin/env node
/**
 * Reproducible converter from a CDISC Controlled Terminology Excel workbook (.xlsx)
 * to the NCI EVS tab-delimited (.tsv) format admitted by Cadence Core (CORE-FEAT-719).
 *
 * Reads `xl/worksheets/sheet2.xml` from the ZIP archive, extracts columns A-H
 * (omitting column I, "Standard and Date"), decodes XML entities, normalizes
 * `\t`, `\r`, and `\n` within cell values to single spaces, and writes UTF-8
 * with LF line endings and a trailing `\n`.
 *
 * Usage:
 *   node scripts/convert-cdisc-ct-xlsx-to-tsv.mjs <input.xlsx> <output.tsv> [--json]
 *
 * Verified output for docs/CDISC/Library/Terminology/SDTM_CT_2024-09-27.xlsx:
 *   - 43,977 rows (1 header + 43,976 entries)
 *   - 12,713,740 bytes
 *   - SHA-256: 4d8953d90674dc5ca72580c46ab179871a30c152312ce3329ce75cd23938c1b5 // pragma: allowlist secret
 */

import { createHash } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { inflateRawSync } from "node:zlib";

const SHEET_ENTRY_NAME = "xl/worksheets/sheet2.xml";
const SHARED_STRINGS_ENTRY_NAME = "xl/sharedStrings.xml";
const TARGET_COLUMNS = new Map([
  ["A", 0],
  ["B", 1],
  ["C", 2],
  ["D", 3],
  ["E", 4],
  ["F", 5],
  ["G", 6],
  ["H", 7],
]);

/**
 * Extracts a single named entry from a ZIP archive buffer using the Central Directory.
 * Supports Stored (method 0) and Deflate (method 8).
 */
function readZipEntry(zipBuffer, entryName) {
  // Locate End of Central Directory (EOCD) signature 0x06054b50 from the tail.
  const minOffset = Math.max(0, zipBuffer.length - 65557);
  let eocdOffset = -1;
  for (let i = zipBuffer.length - 22; i >= minOffset; i -= 1) {
    if (zipBuffer.readUInt32LE(i) === 0x06054b50) {
      eocdOffset = i;
      break;
    }
  }
  if (eocdOffset === -1) {
    throw new Error(
      "Invalid .xlsx archive: missing ZIP End of Central Directory."
    );
  }

  const centralDirSize = zipBuffer.readUInt32LE(eocdOffset + 12);
  const centralDirOffset = zipBuffer.readUInt32LE(eocdOffset + 16);
  const centralDirEnd = centralDirOffset + centralDirSize;

  let cursor = centralDirOffset;
  while (cursor < centralDirEnd) {
    if (zipBuffer.readUInt32LE(cursor) !== 0x02014b50) {
      throw new Error(
        "Invalid .xlsx archive: corrupted ZIP Central Directory header."
      );
    }

    const compressionMethod = zipBuffer.readUInt16LE(cursor + 10);
    const compressedSize = zipBuffer.readUInt32LE(cursor + 20);
    const nameLen = zipBuffer.readUInt16LE(cursor + 28);
    const extraLen = zipBuffer.readUInt16LE(cursor + 30);
    const commentLen = zipBuffer.readUInt16LE(cursor + 32);
    const localHeaderOffset = zipBuffer.readUInt32LE(cursor + 42);
    const name = zipBuffer
      .subarray(cursor + 46, cursor + 46 + nameLen)
      .toString("utf8");

    if (name === entryName) {
      if (zipBuffer.readUInt32LE(localHeaderOffset) !== 0x04034b50) {
        throw new Error(
          `Invalid .xlsx archive: corrupted local header for ${entryName}.`
        );
      }
      const localNameLen = zipBuffer.readUInt16LE(localHeaderOffset + 26);
      const localExtraLen = zipBuffer.readUInt16LE(localHeaderOffset + 28);
      const dataStart = localHeaderOffset + 30 + localNameLen + localExtraLen;
      const compressed = zipBuffer.subarray(
        dataStart,
        dataStart + compressedSize
      );

      if (compressionMethod === 0) {
        return Buffer.from(compressed);
      }
      if (compressionMethod === 8) {
        return inflateRawSync(compressed);
      }
      throw new Error(
        `Unsupported ZIP compression method ${compressionMethod} for ${entryName}.`
      );
    }

    cursor += 46 + nameLen + extraLen + commentLen;
  }

  return null;
}

function decodeXmlEntities(text) {
  if (!text.includes("&")) {
    return text;
  }
  return text.replace(
    /&(#x[0-9a-fA-F]+|#[0-9]+|amp|lt|gt|quot|apos);/g,
    (match, entity) => {
      switch (entity) {
        case "amp":
          return "&";
        case "lt":
          return "<";
        case "gt":
          return ">";
        case "quot":
          return '"';
        case "apos":
          return "'";
        default:
          if (entity.startsWith("#x")) {
            return String.fromCodePoint(Number.parseInt(entity.slice(2), 16));
          }
          if (entity.startsWith("#")) {
            return String.fromCodePoint(Number.parseInt(entity.slice(1), 10));
          }
          return match;
      }
    }
  );
}

function extractTextContent(xmlFragment) {
  // Concatenate all <t ...>...</t> elements (handles both plain <is><t> and rich-text <is><r><t>).
  const parts = [];
  const tRegex = /<t(?:\s[^>]*)?>([\s\S]*?)<\/t>/g;
  let match;
  while ((match = tRegex.exec(xmlFragment)) !== null) {
    parts.push(decodeXmlEntities(match[1]));
  }
  return parts.join("");
}

function parseSharedStrings(xmlText) {
  if (!xmlText) {
    return [];
  }
  const strings = [];
  const siRegex = /<si(?:\s[^>]*)?>([\s\S]*?)<\/si>/g;
  let match;
  while ((match = siRegex.exec(xmlText)) !== null) {
    strings.push(extractTextContent(match[1]));
  }
  return strings;
}

function normalizeCellValue(value) {
  return value.replace(/[\t\r\n]/g, " ");
}

export function convertWorkbookBufferToTsv(zipBuffer) {
  const sheetBuf = readZipEntry(zipBuffer, SHEET_ENTRY_NAME);
  if (!sheetBuf) {
    throw new Error(
      `Workbook is missing required worksheet '${SHEET_ENTRY_NAME}'.`
    );
  }

  const sharedStringsBuf = readZipEntry(zipBuffer, SHARED_STRINGS_ENTRY_NAME);
  const sharedStrings = sharedStringsBuf
    ? parseSharedStrings(sharedStringsBuf.toString("utf8"))
    : [];
  const sheetXml = sheetBuf.toString("utf8");

  const sheetDataMatch = /<sheetData(?:\s[^>]*)?>([\s\S]*?)<\/sheetData>/.exec(
    sheetXml
  );
  if (!sheetDataMatch) {
    throw new Error(
      `Worksheet '${SHEET_ENTRY_NAME}' contains no <sheetData> element.`
    );
  }

  const sheetData = sheetDataMatch[1];
  const rowsOut = [];
  const rowRegex = /<row\b[^>]*>([\s\S]*?)<\/row>/g;
  const cellRegex = /<c\b([^>]*?)(?:\/>|>([\s\S]*?)<\/c>)/g;

  let rowMatch;
  while ((rowMatch = rowRegex.exec(sheetData)) !== null) {
    const cells = ["", "", "", "", "", "", "", ""];
    const rowBody = rowMatch[1];
    cellRegex.lastIndex = 0;

    let cellMatch;
    while ((cellMatch = cellRegex.exec(rowBody)) !== null) {
      const attrs = cellMatch[1];
      const body = cellMatch[2] ?? "";

      const refMatch = /\br="([A-Z]+)\d+"/.exec(attrs);
      if (!refMatch) {
        continue;
      }
      const colIndex = TARGET_COLUMNS.get(refMatch[1]);
      if (colIndex === undefined) {
        continue;
      }

      const typeMatch = /\bt="([^"]+)"/.exec(attrs);
      const cellType = typeMatch ? typeMatch[1] : "";
      let rawValue = "";

      if (cellType === "inlineStr") {
        const isMatch = /<is(?:\s[^>]*)?>([\s\S]*?)<\/is>/.exec(body);
        if (isMatch) {
          rawValue = extractTextContent(isMatch[1]);
        }
      } else if (cellType === "s") {
        const vMatch = /<v(?:\s[^>]*)?>([\s\S]*?)<\/v>/.exec(body);
        if (vMatch) {
          const idx = Number.parseInt(vMatch[1].trim(), 10);
          rawValue =
            Number.isInteger(idx) && idx >= 0 && idx < sharedStrings.length
              ? sharedStrings[idx]
              : "";
        }
      } else {
        const vMatch = /<v(?:\s[^>]*)?>([\s\S]*?)<\/v>/.exec(body);
        if (vMatch) {
          rawValue = decodeXmlEntities(vMatch[1]);
        }
      }

      cells[colIndex] = normalizeCellValue(rawValue);
    }

    rowsOut.push(cells.join("\t"));
  }

  const tsvBuffer = Buffer.from(`${rowsOut.join("\n")}\n`, "utf8");
  return {
    tsvBuffer,
    rows: rowsOut.length,
    bytes: tsvBuffer.length,
    sha256: createHash("sha256").update(tsvBuffer).digest("hex"),
  };
}

function main() {
  const args = process.argv.slice(2);
  const emitJson = args.includes("--json");
  const positional = args.filter((a) => a !== "--json");

  if (positional.length < 2) {
    console.error(
      "Usage: node scripts/convert-cdisc-ct-xlsx-to-tsv.mjs <input.xlsx> <output.tsv> [--json]"
    );
    process.exit(1);
  }

  const inputPath = resolve(positional[0]);
  const outputPath = resolve(positional[1]);
  const workbookBuffer = readFileSync(inputPath);
  const sourceSha256 = createHash("sha256")
    .update(workbookBuffer)
    .digest("hex");

  const result = convertWorkbookBufferToTsv(workbookBuffer);
  mkdirSync(dirname(outputPath), { recursive: true });
  writeFileSync(outputPath, result.tsvBuffer);

  if (emitJson) {
    console.log(
      JSON.stringify(
        {
          format: "nci-evs-tsv",
          source_file: inputPath,
          source_workbook_sha256: sourceSha256,
          output_file: outputPath,
          output_sha256: result.sha256,
          rows: result.rows,
          bytes: result.bytes,
        },
        null,
        2
      )
    );
  } else {
    console.log(
      `Converted ${inputPath} -> ${outputPath} (${result.rows} rows, ${result.bytes} bytes, sha256=${result.sha256}, source_sha256=${sourceSha256})`
    );
  }
}

const isDirectRun =
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isDirectRun) {
  main();
}
