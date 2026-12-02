import path from "node:path";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { describe, expect, it } from "vitest";
import { SUBJECT_PORTAL_NON_DEMO_STUBBED_VIEWS } from "../../../scripts/vite-strip-demo-fixtures.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const PORTAL_ROOT = path.resolve(__dirname, "..");
const VITE_CONFIG_PATH = path.resolve(PORTAL_ROOT, "vite.config.js");

const DEMO_TAB_ICON_MODULES = [
  "clipboard-list",
  "trending-up",
  "mail",
  "file-signature",
  "file-pen-line",
  "scroll-text",
];

describe("subject-portal non-demo production bundle stripping", () => {
  it("excludes all six DEMO_AVAILABLE_SCREENS views and five demo tab icons while keeping WalletView and Wallet icon", async () => {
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

      for (const demoView of SUBJECT_PORTAL_NON_DEMO_STUBBED_VIEWS) {
        expect(
          allModuleIds.filter((id) => id.includes(`/src/views/${demoView}`))
        ).toEqual([]);
      }

      // Zero third-party lucide-vue-next modules remain, packages/ui/src/icons/routeIcons.js stays lazy
      // outside the cold-boot static closure, and the subject-portal cold-boot closure tree-shakes all
      // demo tab vector modules while keeping wallet.js.
      expect(
        allModuleIds.filter((id) => id.includes("lucide-vue-next"))
      ).toEqual([]);
      expect(
        entryModuleIds.filter((id) =>
          id.endsWith("/packages/ui/src/icons/routeIcons.js")
        )
      ).toEqual([]);
      for (const iconSlug of DEMO_TAB_ICON_MODULES) {
        expect(
          entryModuleIds.filter((id) =>
            id.endsWith(`/packages/ui/src/icons/vectors/${iconSlug}.js`)
          )
        ).toEqual([]);
      }
      expect(
        allModuleIds.filter((id) =>
          id.endsWith("/packages/ui/src/icons/vectors/scroll-text.js")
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
          id.endsWith("/packages/ui/src/icons/vectors/wallet.js")
        )
      ).toBe(true);

      const combinedCode = chunks.map((chunk) => chunk.code).join("\n");
      expect(combinedCode).not.toContain(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91Jpz"
      );
    } finally {
      if (previousDemoMode === undefined) {
        delete process.env.VITE_DEMO_MODE;
      } else {
        process.env.VITE_DEMO_MODE = previousDemoMode;
      }
    }
  }, 30_000);
});
