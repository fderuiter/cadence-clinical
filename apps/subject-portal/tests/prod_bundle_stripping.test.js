import path from "node:path";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { describe, expect, it } from "vitest";
import { loadDemoStripManifest } from "../../../scripts/vite-strip-demo-fixtures.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PORTAL_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(PORTAL_ROOT, "vite.config.js");
const { stubbedViews: PORTAL_NON_DEMO_STUBBED_VIEWS } =
  loadDemoStripManifest(PORTAL_ROOT);

const DEMO_TAB_ICON_MODULES = [
  "clipboard-list",
  "trending-up",
  "mail",
  "scroll-text",
];

describe("subject-portal non-demo production bundle stripping", () => {
  it("excludes all five demo-gated views and four demo tab icons while keeping ConsentView, WalletView, and their icons", async () => {
    const previousDemoMode = process.env.VITE_DEMO_MODE;
    delete process.env.VITE_DEMO_MODE;

    try {
      const result = await build({
        root: PORTAL_ROOT,
        configFile: VITE_CONFIG_PATH,
        mode: "production",
        logLevel: "silent",
        build: {
          write: false,
          minify: false,
        },
      });

      const outputs = Array.isArray(result) ? result : [result];
      const chunks = outputs.flatMap((output) =>
        "output" in output
          ? output.output.filter((item) => item.type === "chunk")
          : []
      );
      const chunksByFile = new Map(
        chunks.map((chunk) => [chunk.fileName, chunk])
      );
      const entryClosureChunks = new Set(
        chunks.filter((chunk) => chunk.isEntry).map((chunk) => chunk.fileName)
      );
      const queue = [...entryClosureChunks];
      while (queue.length > 0) {
        const current = queue.shift();
        const chunk = chunksByFile.get(current);
        for (const imported of chunk?.imports ?? []) {
          if (chunksByFile.has(imported) && !entryClosureChunks.has(imported)) {
            entryClosureChunks.add(imported);
            queue.push(imported);
          }
        }
      }

      const allModuleIds = chunks.flatMap((chunk) =>
        Object.keys(chunk.modules).map((id) => id.replace(/\\/g, "/"))
      );
      const entryModuleIds = Array.from(entryClosureChunks).flatMap(
        (fileName) =>
          Object.keys(chunksByFile.get(fileName).modules).map((id) =>
            id.replace(/\\/g, "/")
          )
      );

      for (const demoView of PORTAL_NON_DEMO_STUBBED_VIEWS) {
        expect(
          allModuleIds.filter((id) => id.includes(`/src/views/${demoView}`))
        ).toEqual([]);
      }

      // packages/ui/src/icons/routeIcons.js must stay lazy outside the cold-boot static closure,
      // and the subject-portal cold-boot closure must tree-shake all demo tab icons while keeping Wallet.
      expect(
        entryModuleIds.filter((id) =>
          id.endsWith("/packages/ui/src/icons/routeIcons.js")
        )
      ).toEqual([]);
      for (const iconSlug of DEMO_TAB_ICON_MODULES) {
        expect(
          entryModuleIds.filter((id) =>
            new RegExp(`lucide-vue-next/.*/${iconSlug}\\.(?:m?js|cjs)`).test(id)
          )
        ).toEqual([]);
      }
      expect(
        allModuleIds.filter((id) =>
          /lucide-vue-next\/.*\/scroll-text\.(?:m?js|cjs)/.test(id)
        )
      ).toEqual([]);

      expect(
        allModuleIds.some((id) => id.includes("/src/views/WalletView.vue"))
      ).toBe(true);
      expect(
        allModuleIds.some((id) => id.includes("/src/views/UnavailableView.vue"))
      ).toBe(true);
      expect(
        entryModuleIds.some((id) =>
          /lucide-vue-next\/.*\/wallet\.(?:m?js|cjs)/.test(id)
        )
      ).toBe(true);

      const combinedCode = chunks.map((chunk) => chunk.code).join("\n");
      expect(combinedCode).not.toContain(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91Jpz"
      );
      expect(combinedCode).not.toContain("mock_token");
      expect(combinedCode).not.toContain("mock_user_id");
      expect(combinedCode).not.toContain("mock_study_id");
      expect(combinedCode).not.toContain("mock_site_id");
      expect(combinedCode).not.toContain("mock_tenant_id");
    } finally {
      if (previousDemoMode === undefined) {
        delete process.env.VITE_DEMO_MODE;
      } else {
        process.env.VITE_DEMO_MODE = previousDemoMode;
      }
    }
  }, 30_000);
});
