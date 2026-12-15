import { describe, expect, it } from "vitest";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { pathToFileURL } from "node:url";

import {
  loadEnvShards,
  main,
  renderEnvRegistry,
} from "../generate-env-registry.mjs";

function createTempEnvRepo(overrides = {}) {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "cadence-env-shards-"));
  const envDir = path.join(tmpDir, "docs", "env");
  fs.mkdirSync(envDir, { recursive: true });

  const manifest = overrides.manifest ?? {
    doc_title: "Environment Variables",
    doc_intro: ["Intro paragraph."],
    env_banner: ["# Banner"],
    domains: ["hosting", "database"],
  };
  fs.writeFileSync(
    path.join(envDir, "manifest.json"),
    `${JSON.stringify(manifest, null, 2)}\n`,
    "utf8"
  );

  const shards = overrides.shards ?? {
    hosting: {
      domain: "hosting",
      title: "Hosting",
      env_header: ["Hosting"],
      columns: ["Key", "Read by", "Default", "Required"],
      entries: [
        {
          key: "ASPNETCORE_ENVIRONMENT",
          read_by: "`apps/gateway/src/Program.cs`",
          default: "`Production`",
          required: "no",
          example_value: "Development",
          example_comment: ["Host environment."],
        },
      ],
    },
    database: {
      domain: "database",
      title: "Database",
      env_header: ["Database"],
      columns: ["Key", "Read by", "Default", "Required"],
      entries: [
        {
          key: "POSTGRES_CONNECTION_STRING",
          read_by: "`packages/database/src/CadenceDatabaseExtensions.cs`",
          default: "none",
          required: "yes",
          example_value:
            "Host=localhost;Password=dev # pragma: allowlist secret",
          allowlist_secret: true,
        },
      ],
    },
  };

  for (const [domain, data] of Object.entries(shards)) {
    fs.writeFileSync(
      path.join(envDir, `${domain}.json`),
      `${JSON.stringify(data, null, 2)}\n`,
      "utf8"
    );
  }

  return {
    dir: tmpDir,
    rootUrl: pathToFileURL(`${tmpDir}${path.sep}`),
    cleanup: () => fs.rmSync(tmpDir, { recursive: true, force: true }),
  };
}

describe("sharded environment variable registry generator", () => {
  it("loads all 14 repository shards with zero duplicate keys and renders deterministically", () => {
    const loaded = loadEnvShards();
    expect(loaded.manifest.domains).toHaveLength(14);
    expect(loaded.shards).toHaveLength(14);
    expect(loaded.activeEnvKeys.size).toBeGreaterThanOrEqual(170);

    const rendered = renderEnvRegistry();
    expect(rendered.envExample.length).toBeGreaterThan(0);
    expect(rendered.envDoc.length).toBeGreaterThan(0);
    expect(rendered.envExample).toContain("POSTGRES_CONNECTION_STRING=");
    expect(rendered.envDoc).toContain(
      "`CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS`"
    );

    const enforceFreshness = process.env.CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS;
    if (
      enforceFreshness === "1" ||
      enforceFreshness?.toLowerCase() === "true"
    ) {
      expect(rendered.envExample).toBe(
        fs.readFileSync(path.resolve(process.cwd(), ".env.example"), "utf8")
      );
      expect(rendered.envDoc).toBe(
        fs.readFileSync(
          path.resolve(process.cwd(), "docs", "ENVIRONMENT_VARIABLES.md"),
          "utf8"
        )
      );
    }
  });

  it("renders deterministically and preserves pragma allowlist secret annotations", () => {
    const repo = createTempEnvRepo();
    try {
      const first = renderEnvRegistry(repo.rootUrl);
      const second = renderEnvRegistry(repo.rootUrl);
      expect(first.envExample).toEqual(second.envExample);
      expect(first.envDoc).toEqual(second.envDoc);
      expect(first.envExample).toContain(
        "POSTGRES_CONNECTION_STRING=Host=localhost;Password=dev # pragma: allowlist secret"
      );
      expect(first.envExample).not.toContain(
        "# pragma: allowlist secret # pragma: allowlist secret"
      );
      expect(first.envDoc).toContain("## Hosting");
      expect(first.envDoc).toContain("## Database");
    } finally {
      repo.cleanup();
    }
  });

  it("rejects duplicate concrete keys across two domain shards", () => {
    const repo = createTempEnvRepo({
      shards: {
        hosting: {
          domain: "hosting",
          title: "Hosting",
          env_header: ["Hosting"],
          columns: ["Key", "Read by", "Default", "Required"],
          entries: [
            {
              key: "SHARED_DUPLICATE_KEY",
              read_by: "`apps/gateway/src/Program.cs`",
              default: "a",
              required: "no",
              example_value: "a",
            },
          ],
        },
        database: {
          domain: "database",
          title: "Database",
          env_header: ["Database"],
          columns: ["Key", "Read by", "Default", "Required"],
          entries: [
            {
              key: "SHARED_DUPLICATE_KEY",
              read_by: "`packages/database/src/CadenceDatabaseExtensions.cs`",
              default: "b",
              required: "no",
              example_value: "b",
            },
          ],
        },
      },
    });
    try {
      expect(() => loadEnvShards(repo.rootUrl)).toThrow(
        /Duplicate environment variable key "SHARED_DUPLICATE_KEY"/
      );
    } finally {
      repo.cleanup();
    }
  });

  it("rejects missing or unexpected shard files", () => {
    const repo = createTempEnvRepo();
    try {
      fs.unlinkSync(path.join(repo.dir, "docs", "env", "database.json"));
      fs.writeFileSync(
        path.join(repo.dir, "docs", "env", "extra.json"),
        "{}\n",
        "utf8"
      );
      expect(() => loadEnvShards(repo.rootUrl)).toThrow(
        /missing=\[database\.json\]; unexpected=\[extra\.json\]/
      );
    } finally {
      repo.cleanup();
    }
  });

  it("supports --dry-run, full write, and --check round-trip", () => {
    const repo = createTempEnvRepo();
    const prevExitCode = process.exitCode;
    try {
      expect(() => main(["--dry-run"], repo.rootUrl)).not.toThrow();
      expect(fs.existsSync(path.join(repo.dir, ".env.example"))).toBe(false);

      main([], repo.rootUrl);
      expect(fs.existsSync(path.join(repo.dir, ".env.example"))).toBe(true);
      expect(
        fs.existsSync(path.join(repo.dir, "docs", "ENVIRONMENT_VARIABLES.md"))
      ).toBe(true);

      process.exitCode = 0;
      main(["--check"], repo.rootUrl);
      expect(process.exitCode).toBe(0);

      fs.appendFileSync(path.join(repo.dir, ".env.example"), "# drift\n");
      process.exitCode = 0;
      main(["--check"], repo.rootUrl);
      expect(process.exitCode).toBe(1);
    } finally {
      process.exitCode = prevExitCode;
      repo.cleanup();
    }
  });
});
