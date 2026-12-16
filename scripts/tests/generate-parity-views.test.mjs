import { describe, expect, it } from "vitest";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { pathToFileURL } from "node:url";

import {
  expectedShardFiles,
  loadAmbDispositionShards,
  loadParityLedgerShards,
  main,
  render,
  scopes,
  seedLedgers,
} from "../generate-parity-views.mjs";

function makeRequirement(scope, idSuffix = "FEAT-701", overrides = {}) {
  return {
    id: `${scope.prefix}-${idSuffix}`,
    kind: idSuffix.startsWith("NFR") ? "NFR" : "FEAT",
    product: scope.product,
    tier: scope.tier,
    title: `Sample requirement ${scope.prefix}-${idSuffix}`,
    spec_path: `docs/clean-room-baseline/02-cadence-specs/${scope.directory}/05-nfr-and-compliance.md`,
    csa_risk: "High",
    surface: "backend",
    ui_allowed: scope.tier !== "tier-3",
    parity_status: "Unassessed",
    assertions_passed: 0,
    assertions_total: 0,
    critical_failure: false,
    disposition: "Unassessed",
    priority: null,
    priority_score: null,
    target_phase:
      scope.tier === "foundation"
        ? "Stage C-1"
        : scope.tier === "tier-3"
          ? "Stage C-3"
          : "Stage C-2",
    scorecard_link: null,
    code_evidence: [],
    test_evidence: [],
    req_ids: [],
    adr_refs: [],
    amb_refs: [],
    gap_summary: null,
    pr_ref: null,
    last_verified_sha: null,
    ...overrides,
  };
}

function makeAmbDisposition(scope, idSuffix = "AMB-701", overrides = {}) {
  return {
    id: `${scope.prefix}-${idSuffix}`,
    product: scope.product,
    kind: idSuffix.startsWith("ADR") ? "ADR" : "AMB",
    summary: `Sample ambiguity ${scope.prefix}-${idSuffix}`,
    status: "Unassessed",
    linked_adr_ids: [],
    rationale: null,
    ...overrides,
  };
}

function createTempParityRepo(shardOverrides = {}, ambOverrides = {}) {
  const tmpDir = fs.mkdtempSync(
    path.join(os.tmpdir(), "cadence-parity-shards-")
  );
  const ledgerDir = path.join(tmpDir, "docs", "parity", "ledger");
  const ambDir = path.join(tmpDir, "docs", "parity", "amb-disposition");
  fs.mkdirSync(ledgerDir, { recursive: true });
  fs.mkdirSync(ambDir, { recursive: true });

  for (const scope of scopes) {
    const fileName = `${scope.product}.json`;
    const rows =
      fileName in shardOverrides
        ? shardOverrides[fileName]
        : [makeRequirement(scope)];
    fs.writeFileSync(
      path.join(ledgerDir, fileName),
      `${JSON.stringify(rows, null, 2)}\n`,
      "utf8"
    );

    const ambRows =
      fileName in ambOverrides
        ? ambOverrides[fileName]
        : [makeAmbDisposition(scope)];
    fs.writeFileSync(
      path.join(ambDir, fileName),
      `${JSON.stringify(ambRows, null, 2)}\n`,
      "utf8"
    );
  }

  fs.writeFileSync(
    path.join(tmpDir, "docs", "parity", "protection-ledger.json"),
    "[]\n",
    "utf8"
  );

  return {
    dir: tmpDir,
    rootUrl: pathToFileURL(`${tmpDir}${path.sep}`),
    cleanup: () => fs.rmSync(tmpDir, { recursive: true, force: true }),
  };
}

describe("sharded parity ledger loader and generator", () => {
  it("loads all canonical domain shards in deterministic ID order", () => {
    const repo = createTempParityRepo();
    try {
      const rows = loadParityLedgerShards(repo.rootUrl);
      expect(rows).toHaveLength(scopes.length);
      const ids = rows.map((row) => row.id);
      const sortedIds = [...ids].sort((a, b) => (a < b ? -1 : Number(a > b)));
      expect(ids).toEqual(sortedIds);
    } finally {
      repo.cleanup();
    }
  });

  it("rejects monolithic docs/parity/parity-ledger.json if reintroduced", () => {
    const repo = createTempParityRepo();
    try {
      fs.writeFileSync(
        path.join(repo.dir, "docs", "parity", "parity-ledger.json"),
        "[]\n",
        "utf8"
      );
      expect(() => loadParityLedgerShards(repo.rootUrl)).toThrow(
        /Monolithic docs\/parity\/parity-ledger\.json has been retired/
      );
    } finally {
      repo.cleanup();
    }
  });

  it("rejects duplicate requirement IDs", () => {
    const coreScope = scopes.find((s) => s.product === "core");
    const repo = createTempParityRepo({
      "core.json": [
        makeRequirement(coreScope, "FEAT-701"),
        makeRequirement(coreScope, "FEAT-701"),
      ],
    });
    try {
      expect(() => loadParityLedgerShards(repo.rootUrl)).toThrow(
        /Duplicate requirement ID "CORE-FEAT-701"/
      );
    } finally {
      repo.cleanup();
    }
  });

  it("rejects rows placed in the wrong domain shard by product or prefix", () => {
    const coreScope = scopes.find((s) => s.product === "core");
    const folioScope = scopes.find((s) => s.product === "folio");

    const wrongProductRepo = createTempParityRepo({
      "folio.json": [makeRequirement(coreScope, "FEAT-701")],
    });
    try {
      expect(() => loadParityLedgerShards(wrongProductRepo.rootUrl)).toThrow(
        /Wrong shard placement for CORE-FEAT-701 in docs\/parity\/ledger\/folio\.json: expected product "folio", found "core"/
      );
    } finally {
      wrongProductRepo.cleanup();
    }

    const wrongPrefixRepo = createTempParityRepo({
      "folio.json": [
        makeRequirement(folioScope, "FEAT-701", { id: "CORE-FEAT-701" }),
      ],
    });
    try {
      expect(() => loadParityLedgerShards(wrongPrefixRepo.rootUrl)).toThrow(
        /Wrong shard placement for CORE-FEAT-701 in docs\/parity\/ledger\/folio\.json: expected ID prefix "FOLI", found "CORE"/
      );
    } finally {
      wrongPrefixRepo.cleanup();
    }
  });

  it("rejects missing or unexpected shard files", () => {
    const repo = createTempParityRepo();
    try {
      fs.unlinkSync(
        path.join(repo.dir, "docs", "parity", "ledger", "lens.json")
      );
      fs.writeFileSync(
        path.join(repo.dir, "docs", "parity", "ledger", "extra.json"),
        "[]\n",
        "utf8"
      );
      expect(() => loadParityLedgerShards(repo.rootUrl)).toThrow(
        /missing=\[lens\.json\]; unexpected=\[extra\.json\]/
      );
    } finally {
      repo.cleanup();
    }
  });

  it("rejects shards with non-canonical formatting or unsorted row order", () => {
    const coreScope = scopes.find((s) => s.product === "core");

    const badIndentRepo = createTempParityRepo();
    try {
      fs.writeFileSync(
        path.join(badIndentRepo.dir, "docs", "parity", "ledger", "core.json"),
        `${JSON.stringify([makeRequirement(coreScope, "FEAT-701")], null, 4)}\n`,
        "utf8"
      );
      expect(() => loadParityLedgerShards(badIndentRepo.rootUrl)).toThrow(
        /Non-canonical formatting or row order in docs\/parity\/ledger\/core\.json/
      );
    } finally {
      badIndentRepo.cleanup();
    }

    const unsortedRepo = createTempParityRepo({
      "core.json": [
        makeRequirement(coreScope, "FEAT-702"),
        makeRequirement(coreScope, "FEAT-701"),
      ],
    });
    try {
      expect(() => loadParityLedgerShards(unsortedRepo.rootUrl)).toThrow(
        /Non-canonical formatting or row order in docs\/parity\/ledger\/core\.json/
      );
    } finally {
      unsortedRepo.cleanup();
    }
  });

  it("renders derived markdown views deterministically from shards", () => {
    const repo = createTempParityRepo();
    try {
      const first = render(repo.rootUrl);
      const second = render(repo.rootUrl);
      expect(first).toEqual(second);
      expect(Object.keys(first).sort()).toEqual([
        "01-foundation-parity-rtm.md",
        "02-tier1-tier2-parity-rtm.md",
        "03-tier3-backend-parity-rtm.md",
        "README.md",
        "protection-ledger.md",
      ]);
      expect(first["README.md"]).toContain("docs/parity/ledger/<product>.json");
      expect(first["README.md"]).toContain(
        "docs/parity/amb-disposition/<product>.json"
      );
      expect(first["README.md"]).toContain(
        "b641144e121117ba06e1e04c7165eb9171b10a02" // pragma: allowlist secret
      );
    } finally {
      repo.cleanup();
    }
  });

  it("loads all 11 repository shards for ledger and AMB dispositions", () => {
    expect(expectedShardFiles).toHaveLength(11);
    const rows = loadParityLedgerShards();
    expect(rows).toHaveLength(814);
    const ambRows = loadAmbDispositionShards();
    expect(ambRows).toHaveLength(215);
    expect(ambRows.filter((row) => row.kind === "AMB")).toHaveLength(205);
    expect(ambRows.filter((row) => row.kind === "ADR")).toHaveLength(10);
  });

  it("rejects monolithic amb-disposition-register.json and invalid AMB shards", () => {
    const coreScope = scopes.find((s) => s.product === "core");
    const folioScope = scopes.find((s) => s.product === "folio");

    const legacyRepo = createTempParityRepo();
    try {
      fs.writeFileSync(
        path.join(
          legacyRepo.dir,
          "docs",
          "parity",
          "amb-disposition-register.json"
        ),
        "[]\n",
        "utf8"
      );
      expect(() => loadAmbDispositionShards(legacyRepo.rootUrl)).toThrow(
        /Monolithic docs\/parity\/amb-disposition-register\.json has been retired/
      );
    } finally {
      legacyRepo.cleanup();
    }

    const dupRepo = createTempParityRepo(
      {},
      {
        "core.json": [
          makeAmbDisposition(coreScope, "AMB-701"),
          makeAmbDisposition(coreScope, "AMB-701"),
        ],
      }
    );
    try {
      expect(() => loadAmbDispositionShards(dupRepo.rootUrl)).toThrow(
        /Duplicate AMB disposition ID "CORE-AMB-701"/
      );
    } finally {
      dupRepo.cleanup();
    }

    const wrongShardRepo = createTempParityRepo(
      {},
      {
        "folio.json": [
          makeAmbDisposition(folioScope, "AMB-701", { id: "CORE-AMB-701" }),
        ],
      }
    );
    try {
      expect(() => loadAmbDispositionShards(wrongShardRepo.rootUrl)).toThrow(
        /Wrong shard placement for CORE-AMB-701 in docs\/parity\/amb-disposition\/folio\.json/
      );
    } finally {
      wrongShardRepo.cleanup();
    }

    const unsortedRepo = createTempParityRepo(
      {},
      {
        "core.json": [
          makeAmbDisposition(coreScope, "AMB-702"),
          makeAmbDisposition(coreScope, "AMB-701"),
        ],
      }
    );
    try {
      expect(() => loadAmbDispositionShards(unsortedRepo.rootUrl)).toThrow(
        /Non-canonical formatting or row order in docs\/parity\/amb-disposition\/core\.json/
      );
    } finally {
      unsortedRepo.cleanup();
    }
  });

  it("rejects --seed when ledger directory contains an unexpected file without partial writes, and succeeds after removal", () => {
    const tmpDir = fs.mkdtempSync(
      path.join(os.tmpdir(), "cadence-parity-seed-unexpected-")
    );
    const rootUrl = pathToFileURL(`${tmpDir}${path.sep}`);
    const parityDir = path.join(tmpDir, "docs", "parity");
    const ledgerDir = path.join(parityDir, "ledger");
    const extraPath = path.join(ledgerDir, "extra.json");
    fs.mkdirSync(ledgerDir, { recursive: true });
    fs.writeFileSync(extraPath, '{"unexpected":true}\n', "utf8");

    try {
      expect(() => main(["--seed"], rootUrl)).toThrow(
        /Seeding requires an empty ledger directory\./
      );
      expect(fs.readdirSync(ledgerDir)).toEqual(["extra.json"]);
      expect(fs.readFileSync(extraPath, "utf8")).toBe('{"unexpected":true}\n');
      const ambDir = path.join(parityDir, "amb-disposition");
      expect(
        fs.existsSync(path.join(parityDir, "protection-ledger.json"))
      ).toBe(false);
      expect(fs.existsSync(ambDir)).toBe(false);

      fs.unlinkSync(extraPath);
      expect(() => main(["--seed"], rootUrl)).not.toThrow();
      expect(fs.readdirSync(ledgerDir).sort()).toEqual(expectedShardFiles);
      expect(fs.readdirSync(ambDir).sort()).toEqual(expectedShardFiles);
      expect(
        fs.existsSync(path.join(parityDir, "protection-ledger.json"))
      ).toBe(true);
      expect(
        fs.existsSync(path.join(parityDir, "amb-disposition-register.json"))
      ).toBe(false);
      expect(loadParityLedgerShards(rootUrl)).toHaveLength(814);
      expect(loadAmbDispositionShards(rootUrl)).toHaveLength(215);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("writes no files when ambiguitySeeds fails during seedLedgers", () => {
    const tmpDir = fs.mkdtempSync(
      path.join(os.tmpdir(), "cadence-parity-seed-amb-fail-")
    );
    const rootUrl = pathToFileURL(`${tmpDir}${path.sep}`);
    const parityDir = path.join(tmpDir, "docs", "parity");
    const ledgerDir = path.join(parityDir, "ledger");

    try {
      expect(() =>
        seedLedgers(rootUrl, {
          computeRequirements: () =>
            scopes.map((scope) => makeRequirement(scope)),
          computeAmbiguities: () => {
            throw new Error("Simulated ambiguity seed failure");
          },
        })
      ).toThrow(/Simulated ambiguity seed failure/);
      expect(fs.existsSync(ledgerDir)).toBe(false);
      expect(fs.existsSync(parityDir)).toBe(false);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("cleans up only files created by the failing seedLedgers invocation on write failure", () => {
    const tmpDir = fs.mkdtempSync(
      path.join(os.tmpdir(), "cadence-parity-seed-write-fail-")
    );
    const rootUrl = pathToFileURL(`${tmpDir}${path.sep}`);
    const parityDir = path.join(tmpDir, "docs", "parity");
    const ledgerDir = path.join(parityDir, "ledger");
    const unrelatedFile = path.join(parityDir, "README.md");
    fs.mkdirSync(parityDir, { recursive: true });
    fs.writeFileSync(unrelatedFile, "# Existing\n", "utf8");

    let writeCount = 0;
    try {
      expect(() =>
        seedLedgers(rootUrl, {
          computeRequirements: () =>
            scopes.map((scope) => makeRequirement(scope)),
          computeAmbiguities: () => [],
          writeFile: (fileUrl, content, options) => {
            writeCount += 1;
            if (writeCount === 4) {
              throw new Error("Simulated disk write failure");
            }
            fs.writeFileSync(fileUrl, content, options);
          },
        })
      ).toThrow(/Simulated disk write failure/);
      expect(fs.existsSync(ledgerDir)).toBe(false);
      expect(fs.readdirSync(parityDir)).toEqual(["README.md"]);
      expect(fs.readFileSync(unrelatedFile, "utf8")).toBe("# Existing\n");
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
