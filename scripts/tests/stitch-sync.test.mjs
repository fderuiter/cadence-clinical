import { describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

import {
  STREAMS,
  collectAdrGovernance,
  collectDocumentBundle,
  findExistingContextId,
  parseArgs,
  planSyncActions,
  runSync,
  validateContextPayload,
} from "../stitch-sync.mjs";

const CONTEXT_BODY_SCHEMA = {
  type: "object",
  properties: {
    annotations: {
      type: "object",
      additionalProperties: { type: "string" },
    },
    data: {
      anyOf: [{ type: "object" }, { type: "string", minLength: 1 }],
    },
    dataSource: { type: "string", minLength: 1 },
    description: { type: "string", minLength: 1 },
    expireTime: { type: "string" },
    schema: { type: "string" },
  },
  required: ["data", "description"],
  additionalProperties: false,
};

function createTempRepo() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "cadence-stitch-sync-"));
  fs.mkdirSync(path.join(root, "docs", "adr"), { recursive: true });
  fs.mkdirSync(path.join(root, "products", "beacon"), { recursive: true });
  fs.mkdirSync(path.join(root, "products", "folio"), { recursive: true });

  fs.writeFileSync(
    path.join(root, "docs", "adr", "adr-registry.json"),
    JSON.stringify({
      summary: {
        total: 3,
        active: 2,
        byStatus: {
          Accepted: 1,
          Amended: 1,
          Proposed: 0,
          Superseded: 1,
          Deprecated: 0,
        },
        activeWithConcreteEnforcement: 1,
        activeWithScheduledEnforcement: 0,
        activeWithProcessEnforcement: 1,
        enforcementCoveragePercent: 50,
      },
      adrs: [
        {
          id: "ADR-001",
          title: "Concrete Enforced Decision",
          path: "docs/adr/adr-001.md",
          date: "2026-12-01",
          lastRevised: "2026-12-02",
          status: "Accepted",
          scope: ["Core", "Folio"],
          gxpImpact: ["21 CFR Part 11"],
          enforcedBy: ["tests/ArchitectureTests.cs"],
        },
        {
          id: "ADR-002",
          title: "Process Only Decision",
          path: "docs/adr/adr-002.md",
          date: "2026-11-15",
          lastRevised: "2026-12-01",
          status: "Amended",
          scope: ["Beacon"],
          gxpImpact: ["None"],
          enforcedBy: ["Process"],
        },
        {
          id: "ADR-003",
          title: "Superseded Decision",
          path: "docs/adr/adr-003.md",
          date: "2026-07-01",
          lastRevised: "2026-12-01",
          status: "Superseded",
          scope: ["Core"],
          gxpImpact: ["None"],
          enforcedBy: ["Process"],
        },
      ],
    }),
    "utf8"
  );

  fs.writeFileSync(path.join(root, "AGENTS.md"), "# Agents\nRule 1\n", "utf8");
  fs.writeFileSync(
    path.join(root, "products", "beacon", "PRODUCT.md"),
    "# Cadence Beacon\n",
    "utf8"
  );
  fs.writeFileSync(
    path.join(root, "products", "folio", "PRODUCT.md"),
    "# Cadence Folio\n",
    "utf8"
  );

  return root;
}

describe("scripts/stitch-sync", () => {
  it("parses CLI flags cleanly", () => {
    const parsed = parseArgs([
      "--dry-run",
      "--stream",
      "adr-governance,steer-foundation-docs",
      "--stream",
      "steer-product-charters",
      "--workspace",
      "ws-123",
      "--expire-days",
      "30",
      "--json",
    ]);

    expect(parsed.dryRun).toBe(true);
    expect(parsed.streams).toEqual([
      "adr-governance",
      "steer-foundation-docs",
      "steer-product-charters",
    ]);
    expect(parsed.workspace).toBe("ws-123");
    expect(parsed.expireDays).toBe(30);
    expect(parsed.json).toBe(true);
  });

  it("collects ADR governance snapshot with scope breakdown and process-only active ADRs", () => {
    const repoRoot = createTempRepo();
    try {
      const payload = collectAdrGovernance(repoRoot, {
        gitSha: "abc1234",
        branch: "main",
        collectedAt: "2026-12-04T20:00:00.000Z",
      });

      expect(payload.dataSource).toBe("cadence-adr-governance");
      expect(payload.schema).toBe("application/json");
      expect(payload.description).toContain("3 total");
      expect(payload.description).toContain("2 active");
      expect(payload.annotations).toMatchObject({
        stream: "adr-governance",
        managedBy: "scripts/stitch-sync.mjs",
        gitSha: "abc1234",
        branch: "main",
      });
      expect(payload.data.summary.enforcementCoveragePercent).toBe(50);
      expect(payload.data.byScope.Core).toEqual({
        active: 1,
        concreteEnforced: 1,
        scheduledOnly: 0,
        processOnly: 0,
      });
      expect(payload.data.byScope.Beacon).toEqual({
        active: 1,
        concreteEnforced: 0,
        scheduledOnly: 0,
        processOnly: 1,
      });
      expect(payload.data.processOnlyActiveAdrs).toHaveLength(1);
      expect(payload.data.processOnlyActiveAdrs[0].id).toBe("ADR-002");

      expect(() =>
        validateContextPayload(payload, CONTEXT_BODY_SCHEMA)
      ).not.toThrow();
    } finally {
      fs.rmSync(repoRoot, { recursive: true, force: true });
    }
  });

  it("collects document bundles with deterministic content hashes", () => {
    const repoRoot = createTempRepo();
    try {
      const payload = collectDocumentBundle(
        repoRoot,
        {
          gitSha: "abc1234",
          branch: "main",
          collectedAt: "2026-12-04T20:00:00.000Z",
        },
        {
          streamId: "steer-product-charters",
          dataSource: "cadence-steer-products",
          title: "Product charters",
          paths: ["products/beacon/PRODUCT.md", "products/folio/PRODUCT.md"],
        }
      );

      expect(payload.dataSource).toBe("cadence-steer-products");
      expect(payload.data.documentCount).toBe(2);
      expect(payload.data.bundleSha256).toMatch(/^[a-f0-9]{64}$/);
      expect(payload.data.documents.map((doc) => doc.path)).toEqual([
        "products/beacon/PRODUCT.md",
        "products/folio/PRODUCT.md",
      ]);
      expect(() =>
        validateContextPayload(payload, CONTEXT_BODY_SCHEMA)
      ).not.toThrow();
    } finally {
      fs.rmSync(repoRoot, { recursive: true, force: true });
    }
  });

  it("rejects payloads with disallowed fields or non-string annotations", () => {
    expect(() =>
      validateContextPayload(
        {
          dataSource: "cadence-adr-governance",
          description: "Valid description",
          data: { ok: true },
          unexpectedField: true,
        },
        CONTEXT_BODY_SCHEMA
      )
    ).toThrow(/unexpectedField/);

    expect(() =>
      validateContextPayload(
        {
          dataSource: "cadence-adr-governance",
          description: "Valid description",
          data: { ok: true },
          annotations: { count: 42 },
        },
        CONTEXT_BODY_SCHEMA
      )
    ).toThrow(/annotations\.count/);
  });

  it("matches existing managed contexts by stream annotation or dataSource for rolling edits", () => {
    const existing = [
      {
        id: "ctx-1",
        dataSource: "cadence-adr-governance",
        annotations: {
          stream: "adr-governance",
          managedBy: "scripts/stitch-sync.mjs",
        },
      },
      {
        id: "ctx-2",
        dataSource: "cadence-steer-products",
      },
      {
        id: "ctx-manual",
        dataSource: "manual",
        description: "Legacy manual upload",
      },
    ];

    expect(
      findExistingContextId(existing, {
        id: "adr-governance",
        dataSource: "cadence-adr-governance",
      })
    ).toBe("ctx-1");

    expect(
      findExistingContextId(existing, {
        id: "steer-product-charters",
        dataSource: "cadence-steer-products",
      })
    ).toBe("ctx-2");

    expect(
      findExistingContextId(existing, {
        id: "steer-foundation-docs",
        dataSource: "cadence-steer-foundation",
      })
    ).toBeNull();
  });

  it("plans edit for existing snapshots and create for new ones", () => {
    const planned = planSyncActions(
      [
        {
          stream: {
            id: "adr-governance",
            dataSource: "cadence-adr-governance",
          },
          payload: { description: "ADR", data: {} },
        },
        {
          stream: {
            id: "steer-foundation-docs",
            dataSource: "cadence-steer-foundation",
          },
          payload: { description: "Foundation", data: {} },
        },
      ],
      [{ id: "ctx-existing", dataSource: "cadence-adr-governance" }]
    );

    expect(
      planned.map((item) => [item.stream.id, item.verb, item.contextId])
    ).toEqual([
      ["adr-governance", "edit", "ctx-existing"],
      ["steer-foundation-docs", "create", null],
    ]);
  });

  it("runs schema validation and executes stitch edit/create with --dry-run", () => {
    const repoRoot = createTempRepo();
    const execStitch = vi.fn((args) => {
      if (args[0] === "create" && args.includes("--schema")) {
        return {
          properties: { body: CONTEXT_BODY_SCHEMA },
        };
      }
      if (args[0] === "find" && args[1] === "contexts") {
        return {
          success: true,
          data: {
            items: [{ id: "ctx-adr-1", dataSource: "cadence-adr-governance" }],
          },
        };
      }
      return {
        success: true,
        data: {
          dryRun: true,
          verb: args[0],
          id: args[2] === "ctx-adr-1" ? "ctx-adr-1" : null,
        },
      };
    });

    try {
      const report = runSync(
        {
          repoRoot,
          dryRun: true,
          streams: ["adr-governance"],
          workspace: "5d34a130-b5fd-4cdc-be20-246a7a98fa84",
        },
        {
          execStitch,
          getGitMeta: () => ({
            gitSha: "deadbee",
            branch: "main",
            collectedAt: "2026-12-04T20:00:00.000Z",
          }),
        }
      );

      expect(report.dryRun).toBe(true);
      expect(report.results).toHaveLength(1);
      expect(report.results[0]).toMatchObject({
        stream: "adr-governance",
        verb: "edit",
        contextId: "ctx-adr-1",
        status: "dry-run",
      });

      const mutationCall = execStitch.mock.calls.find(
        ([args]) => args[0] === "edit" && args[1] === "context"
      );
      expect(mutationCall).toBeDefined();
      expect(mutationCall[0]).toContain("--dry-run");
      expect(mutationCall[0]).toContain("-w");
      expect(mutationCall[0]).toContain("5d34a130-b5fd-4cdc-be20-246a7a98fa84");
    } finally {
      fs.rmSync(repoRoot, { recursive: true, force: true });
    }
  });

  it("exposes all four Steer governance and architecture streams", () => {
    expect(STREAMS.map((stream) => stream.id)).toEqual([
      "adr-governance",
      "steer-foundation-docs",
      "steer-domain-charters",
      "steer-product-charters",
    ]);
  });
});
