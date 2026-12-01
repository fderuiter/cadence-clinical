import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { createRequire } from "node:module";
import { afterEach, describe, expect, it } from "vitest";

const require = createRequire(import.meta.url);
const webAppDir = path.resolve(process.cwd());
const repoRoot = path.resolve(webAppDir, "../..");
const scriptPath = path.join(
  repoRoot,
  "scripts/check_duplicate_identifiers.js"
);
const realClinicalEcrfPath = path.join(
  webAppDir,
  "src/stores/demo/clinicalEcrf.ts"
);

const { checkDuplicates, checkDuplicatesWithFallback } = require(
  scriptPath
) as {
  checkDuplicates: (filePath: string) => {
    ids: string[];
    duplicates: string[];
  };
  checkDuplicatesWithFallback: (
    code: string,
    filePath: string
  ) => {
    ids: string[];
    duplicates: string[];
  };
};

const tempDirs: string[] = [];

function writeFixture(code: string, filename = "clinicalEcrf.ts"): string {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "ecrf-dup-id-"));
  tempDirs.push(dir);
  const filePath = path.join(dir, filename);
  fs.writeFileSync(filePath, code, "utf8");
  return filePath;
}

afterEach(() => {
  while (tempDirs.length > 0) {
    const dir = tempDirs.pop();
    if (dir && fs.existsSync(dir)) {
      fs.rmSync(dir, { recursive: true, force: true });
    }
  }
});

describe("scripts/check_duplicate_identifiers.js", () => {
  it("passes cleanly on apps/web/src/stores/demo/clinicalEcrf.ts in both TypeScript AST and fallback modes", () => {
    const astResult = checkDuplicates(realClinicalEcrfPath);
    const code = fs.readFileSync(realClinicalEcrfPath, "utf8");
    const fallbackResult = checkDuplicatesWithFallback(
      code,
      realClinicalEcrfPath
    );

    expect(astResult.ids.length).toBeGreaterThan(0);
    expect(astResult.duplicates).toEqual([]);
    expect(fallbackResult).toEqual(astResult);
  });

  it.each([
    {
      name: "hexadecimal escape (\\x76ssbp vs vssbp)",
      firstExpr: '"vssbp"',
      secondExpr: '"\\x76ssbp"',
      expectedId: "vssbp",
    },
    {
      name: "four-digit Unicode escape (\\u0076ssbp vs vssbp)",
      firstExpr: '"vssbp"',
      secondExpr: '"\\u0076ssbp"',
      expectedId: "vssbp",
    },
    {
      name: "code-point Unicode escape (\\u{76}ssbp vs vssbp)",
      firstExpr: '"vssbp"',
      secondExpr: '"\\u{76}ssbp"',
      expectedId: "vssbp",
    },
    {
      name: "identity escape (v\\ssbp vs vssbp)",
      firstExpr: '"vssbp"',
      secondExpr: '"v\\ssbp"',
      expectedId: "vssbp",
    },
    {
      name: "LF and CRLF line continuations",
      firstExpr: '"vs\\\nsbp"',
      secondExpr: '"vs\\\r\nsbp"',
      expectedId: "vssbp",
    },
    {
      name: "single-character control escape vs Unicode escape (\\n vs \\u000a)",
      firstExpr: '"line\\nid"',
      secondExpr: '"line\\u000aid"',
      expectedId: "line\nid",
    },
    {
      name: "escaped single quote vs unescaped single quote in double-quoted literal",
      firstExpr: "'field\\'s_id'",
      secondExpr: '"field\'s_id"',
      expectedId: "field's_id",
    },
    {
      name: "escaped backslash vs hex backslash (\\\\ vs \\x5c)",
      firstExpr: '"field\\\\id"',
      secondExpr: '"field\\x5cid"',
      expectedId: "field\\id",
    },
    {
      name: "no-substitution template literal with TypeScript as-const wrapper",
      firstExpr: "`vssbp` as const",
      secondExpr: '"\\x76ssbp"',
      expectedId: "vssbp",
    },
  ])(
    "detects duplicate escaped field IDs across AST, fallback, and CLI execution: $name",
    ({ firstExpr, secondExpr, expectedId }) => {
      const code = `export function createClinicalEcrfState() {
  return {
    ecrfFields: [
      { id: ${firstExpr}, label: "First" },
      { id: ${secondExpr}, label: "Second" },
    ],
  };
}
`;
      const fixturePath = writeFixture(code);

      const astResult = checkDuplicates(fixturePath);
      expect(astResult.ids).toEqual([expectedId]);
      expect(astResult.duplicates).toEqual([expectedId]);

      const fallbackResult = checkDuplicatesWithFallback(code, fixturePath);
      expect(fallbackResult.ids).toEqual([expectedId]);
      expect(fallbackResult.duplicates).toEqual([expectedId]);

      let exitStatus: number | null = 0;
      let stderrOutput = "";
      try {
        execFileSync(process.execPath, [scriptPath, fixturePath], {
          encoding: "utf8",
          stdio: ["ignore", "pipe", "pipe"],
        });
      } catch (err) {
        const execErr = err as { status?: number | null; stderr?: string };
        exitStatus = execErr.status ?? 1;
        stderrOutput = String(execErr.stderr ?? "");
      }

      expect(exitStatus).toBe(1);
      expect(stderrOutput).toContain("Duplicate eCRF field identifiers");
    }
  );

  it("recognizes escaped property keys and computed string keys", () => {
    const code = `export const store = {
  ecrfFields: [
    { \\u0069d: "vssbp", label: "First" },
    { ["id"]: "\\u0076ssbp", label: "Second" },
  ],
};
`;
    const fixturePath = writeFixture(code);

    expect(checkDuplicates(fixturePath)).toEqual({
      ids: ["vssbp"],
      duplicates: ["vssbp"],
    });
    expect(checkDuplicatesWithFallback(code, fixturePath)).toEqual({
      ids: ["vssbp"],
      duplicates: ["vssbp"],
    });
  });

  it("keeps distinct escaped sequences separate without false positives", () => {
    const code = `export const store = {
  ecrfFields: [
    { id: "vs\\nsbp", label: "Newline" },
    { id: "vs\\\\nsbp", label: "Literal backslash-n" },
  ],
};
`;
    const fixturePath = writeFixture(code);

    expect(checkDuplicates(fixturePath)).toEqual({
      ids: ["vs\nsbp", "vs\\nsbp"],
      duplicates: [],
    });
    expect(checkDuplicatesWithFallback(code, fixturePath)).toEqual({
      ids: ["vs\nsbp", "vs\\nsbp"],
      duplicates: [],
    });
  });

  it.each([
    {
      name: "malformed hex escape",
      literal: '"\\xZZ"',
    },
    {
      name: "strict-mode octal escape",
      literal: '"\\166ssbp"',
    },
    {
      name: "strict-mode decimal escape after \\0",
      literal: '"\\08ssbp"',
    },
  ])("fails closed on invalid escape sequences: $name", ({ literal }) => {
    const code = `export const store = {
  ecrfFields: [
    { id: ${literal}, label: "Malformed" },
  ],
};
`;
    const fixturePath = writeFixture(code);

    expect(() => checkDuplicates(fixturePath)).toThrow(SyntaxError);
    expect(() => checkDuplicatesWithFallback(code, fixturePath)).toThrow(
      SyntaxError
    );
  });
});
