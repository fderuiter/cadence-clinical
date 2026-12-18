import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import * as rootUi from "../index.js";
import * as componentsSubpath from "../components.js";
import * as composablesSubpath from "../composables.js";
import * as iconsSubpath from "../icons.js";
import * as signingSubpath from "../signing.js";
import * as sessionSubpath from "../session.js";
import * as scopeSubpath from "../callerScope.js";
import * as transportSubpath from "../transport.js";
import * as econsentSubpath from "../econsent.js";
import * as buildersSubpath from "../builders.js";
import * as themeSubpath from "../src/utils/themeController.js";

const uiRoot = path.resolve(__dirname, "..");

function walkVueFiles(dir: string): string[] {
  const results: string[] = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const fullPath = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walkVueFiles(fullPath));
    } else if (entry.name.endsWith(".vue")) {
      results.push(fullPath);
    }
  }
  return results.sort();
}

describe("packages/ui Export Surface & Derived Subpath Parity", () => {
  it("exports every discovered .vue SFC via components.js and declares colocated .d.ts re-exports in components.d.ts", () => {
    const componentsDir = path.join(uiRoot, "src/components");
    const discoveredVueFiles = walkVueFiles(componentsDir);
    expect(discoveredVueFiles.length).toBeGreaterThan(0);

    const componentsRecord = componentsSubpath as Record<string, unknown>;
    const componentsBarrelDts = fs.readFileSync(
      path.join(uiRoot, "components.d.ts"),
      "utf8"
    );

    for (const vueFile of discoveredVueFiles) {
      const componentName = path.basename(vueFile, ".vue");
      expect(
        componentsRecord[componentName],
        `Missing runtime export in packages/ui/components.js for ${componentName}`
      ).toBeDefined();

      const colocatedDtsPath = vueFile.replace(/\.vue$/, ".d.ts");
      expect(
        fs.existsSync(colocatedDtsPath),
        `Missing colocated declaration file: ${path.relative(uiRoot, colocatedDtsPath)}`
      ).toBe(true);

      const colocatedDtsSource = fs.readFileSync(colocatedDtsPath, "utf8");
      expect(
        colocatedDtsSource,
        `${path.relative(uiRoot, colocatedDtsPath)} must declare export const ${componentName}`
      ).toMatch(new RegExp(`export\\s+const\\s+${componentName}\\b`));

      const relImport = `./${path
        .relative(uiRoot, vueFile)
        .replace(/\\/g, "/")
        .replace(/\.vue$/, ".js")}`;
      expect(
        componentsBarrelDts,
        `packages/ui/components.d.ts must re-export ${relImport}`
      ).toContain(`export * from "${relImport}";`);
    }
  });

  it("proves disjoint-union runtime reference identity (===) between root ui and all domain subpaths", () => {
    const rootDomainSubpaths: Record<string, Record<string, unknown>> = {
      "./components": componentsSubpath,
      "./composables": composablesSubpath,
      "./icons": iconsSubpath,
      "./signing": signingSubpath,
      "./session": sessionSubpath,
      "./scope": scopeSubpath,
      "./transport": transportSubpath,
      "./econsent": econsentSubpath,
      "./builders": buildersSubpath,
    };

    const rootRecord = rootUi as Record<string, unknown>;
    const seenOwnerBySymbol = new Map<string, string>();
    const unionKeys = new Set<string>();

    for (const [subpath, mod] of Object.entries(rootDomainSubpaths)) {
      const keys = Object.keys(mod);
      expect(keys.length, `${subpath} should have exports`).toBeGreaterThan(0);
      for (const key of keys) {
        expect(
          seenOwnerBySymbol.has(key),
          `Duplicate symbol collision for "${key}" across ${seenOwnerBySymbol.get(key)} and ${subpath}`
        ).toBe(false);
        seenOwnerBySymbol.set(key, subpath);
        expect(
          rootRecord[key],
          `${subpath}#${key} must match root export identity (===)`
        ).toBe(mod[key]);
        unionKeys.add(key);
      }
    }

    // ./theme exports controller symbols that are also re-exported by ./composables and root ui
    const themeRecord = themeSubpath as Record<string, unknown>;
    const composablesRecord = composablesSubpath as Record<string, unknown>;
    const themeKeys = Object.keys(themeRecord);
    expect(themeKeys.length).toBeGreaterThan(0);
    for (const key of themeKeys) {
      expect(
        rootRecord[key],
        `./theme#${key} must match root export identity (===)`
      ).toBe(themeRecord[key]);
      expect(
        composablesRecord[key],
        `./theme#${key} must match ./composables export identity (===)`
      ).toBe(themeRecord[key]);
    }

    // initHoverDetection lives exclusively on root (alongside the disjoint union of all domain subpaths)
    expect(typeof rootRecord.initHoverDetection).toBe("function");
    expect(seenOwnerBySymbol.has("initHoverDetection")).toBe(false);
    unionKeys.add("initHoverDetection");

    const actualRootKeys = Object.keys(rootRecord).sort();
    expect(actualRootKeys).toEqual([...unionKeys].sort());
  });

  it("declares all existing and domain subpath exports with colocated types in package.json", () => {
    const pkgPath = path.resolve(uiRoot, "package.json");
    const pkg = JSON.parse(fs.readFileSync(pkgPath, "utf8")) as {
      exports: Record<string, string | { types: string; default: string }>;
      sideEffects: string[];
    };

    expect(pkg.sideEffects).toEqual(["*.css"]);

    const requiredKeys = [
      ".",
      "./components",
      "./composables",
      "./icons",
      "./signing",
      "./session",
      "./scope",
      "./transport",
      "./econsent",
      "./builders",
      "./theme",
      "./testing",
      "./clinical",
      "./workflows",
      "./vitest",
      "./tokens.css",
      "./responsive.css",
      "./package.json",
    ];
    for (const key of requiredKeys) {
      expect(pkg.exports[key], `Missing export key ${key}`).toBeDefined();
    }

    const typedSubpaths = [
      "./components",
      "./composables",
      "./icons",
      "./signing",
      "./session",
      "./scope",
      "./transport",
      "./econsent",
      "./builders",
      "./theme",
      "./vitest",
    ];
    for (const key of typedSubpaths) {
      const entry = pkg.exports[key];
      expect(typeof entry).toBe("object");
      if (typeof entry === "object") {
        expect(
          fs.existsSync(path.resolve(uiRoot, entry.types)),
          `Missing types file for ${key}: ${entry.types}`
        ).toBe(true);
        expect(
          fs.existsSync(path.resolve(uiRoot, entry.default)),
          `Missing default file for ${key}: ${entry.default}`
        ).toBe(true);
      }
    }
  });

  it("has no top-level initHoverDetection() side effect in packages/ui/index.js", () => {
    const indexSource = fs.readFileSync(
      path.resolve(uiRoot, "index.js"),
      "utf8"
    );
    expect(indexSource).toContain("export function initHoverDetection()");
    expect(indexSource).not.toMatch(/^\s*initHoverDetection\(\);/m);
  });
});
