import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, describe, expect, it } from "vitest";
import {
  AVAILABLE_SCREENS,
  AUTHENTICATED_SCREENS,
  DEMO_AVAILABLE_SCREENS,
} from "../src/router/availability.js";
import {
  createDemoFixturesPlugin,
  loadDemoStripManifest,
} from "../../../scripts/vite-strip-demo-fixtures.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const subjectPortalDir = path.resolve(__dirname, "..");
const portalRouterImporter = path.join(
  subjectPortalDir,
  "src/router/routes.js"
);
const portalDemoStripManifest = loadDemoStripManifest(subjectPortalDir);

function createResolver(appDir, command, mode) {
  const plugin = createDemoFixturesPlugin(appDir);
  plugin.configResolved?.({ command, mode, env: {} });
  return {
    resolveId: plugin.resolveId,
    load: plugin.load,
  };
}

function parseSubjectPortalRouteViews(routesSource) {
  const importMap = new Map();
  for (const match of routesSource.matchAll(
    /import\s+(\w+)\s+from\s+"\.\.\/views\/([^"]+)";/g
  )) {
    importMap.set(match[1], match[2]);
  }
  for (const match of routesSource.matchAll(
    /const\s+(\w+)\s*=\s*defineAsyncComponent\(\s*\(\)\s*=>\s*import\("\.\.\/views\/([^"]+)"\)\s*\);/g
  )) {
    importMap.set(match[1], match[2]);
  }
  const entries = [];
  for (const match of routesSource.matchAll(
    /name:\s*"([^"]+)",\s*component:\s*(\w+)/g
  )) {
    const viewFile = importMap.get(match[2]);
    if (viewFile) {
      entries.push({ name: match[1], viewFile });
    }
  }
  return entries;
}

describe("apps/subject-portal vite-strip-demo-fixtures manifest parity", () => {
  const originalDemoEnv = process.env.VITE_DEMO_MODE;

  afterEach(() => {
    if (originalDemoEnv === undefined) {
      delete process.env.VITE_DEMO_MODE;
    } else {
      process.env.VITE_DEMO_MODE = originalDemoEnv;
    }
  });

  it("maintains route parity across apps/subject-portal and stubs all demo views only in non-demo builds", () => {
    delete process.env.VITE_DEMO_MODE;
    const portalLiveScreens = new Set([
      ...AVAILABLE_SCREENS,
      ...AUTHENTICATED_SCREENS,
    ]);

    const routesSource = fs.readFileSync(portalRouterImporter, "utf8");
    const portalRouteViews = parseSubjectPortalRouteViews(routesSource);
    expect(portalRouteViews).toHaveLength(7);

    const expectedPortalStubbed = portalRouteViews
      .filter(
        ({ name }) =>
          DEMO_AVAILABLE_SCREENS.has(name) && !portalLiveScreens.has(name)
      )
      .map(({ viewFile }) => viewFile);
    const expectedPortalLive = [
      ...portalRouteViews
        .filter(({ name }) => portalLiveScreens.has(name))
        .map(({ viewFile }) => viewFile),
      "UnavailableView.vue",
    ];

    expect([...expectedPortalStubbed].sort()).toEqual(
      [...portalDemoStripManifest.stubbedViews].sort()
    );
    expect(expectedPortalStubbed).toHaveLength(5);

    const prodBuild = createResolver(subjectPortalDir, "build", "production");
    const demoBuild = createResolver(subjectPortalDir, "build", "demo");
    const devServe = createResolver(subjectPortalDir, "serve", "development");

    for (const viewFile of expectedPortalStubbed) {
      const stubId = prodBuild.resolveId(
        `../views/${viewFile}`,
        portalRouterImporter
      );
      expect(stubId).toBe(`\0virtual:demo-view-prod-stub:${viewFile}`);
      const stubSource = prodBuild.load(stubId);
      const landmark = portalDemoStripManifest.viewLandmarks[viewFile];
      expect(landmark).toBeDefined();
      expect(stubSource).toContain("DemoWorkspaceProdStub");
      expect(stubSource).toContain(`id: "${landmark.id}"`);
      expect(stubSource).toContain('role: "region"');
      expect(stubSource).toContain(`"aria-label": "${landmark.ariaLabel}"`);
      expect(stubSource).toContain("hidden: true");
      expect(stubSource).toContain("inert: true");
      expect(stubSource).not.toContain("aria-labelledby");
      if (viewFile === "TasksView.vue") {
        expect(stubSource).toContain('id: "sync-queue-status-text"');
        expect(stubSource).toContain('role: "status"');
        expect(stubSource).toContain('"aria-live": "polite"');
      } else {
        expect(stubSource).not.toContain("sync-queue-status-text");
      }
      expect(
        demoBuild.resolveId(`../views/${viewFile}`, portalRouterImporter)
      ).toBeNull();
      expect(
        devServe.resolveId(`../views/${viewFile}`, portalRouterImporter)
      ).toBeNull();
    }

    for (const liveFile of expectedPortalLive) {
      expect(
        prodBuild.resolveId(`../views/${liveFile}`, portalRouterImporter)
      ).toBeNull();
    }
  });
});
