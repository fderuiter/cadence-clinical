import fs from "fs";
import path from "path";

/**
 * Removes `dist/mockServiceWorker.js` from standard production bundles while
 * retaining it in demo builds (`VITE_DEMO_MODE=true` or `VITE_ENABLE_MSW=true`).
 *
 * @param {string} appDir - Absolute directory of the Vite app.
 * @returns {import("vite").Plugin}
 */
export function createStripMockWorkerInProdPlugin(appDir) {
  let shouldStripMsw = false;
  let resolvedOutDir = path.resolve(appDir, "dist");
  return {
    name: "strip-mock-worker-in-prod",
    apply: "build",
    configResolved(resolved) {
      resolvedOutDir = path.resolve(
        resolved.root || appDir,
        resolved.build?.outDir || "dist"
      );
      shouldStripMsw =
        resolved.mode === "production" &&
        resolved.build?.write !== false &&
        process.env.VITE_DEMO_MODE !== "true" &&
        process.env.VITE_ENABLE_MSW !== "true";
    },
    closeBundle() {
      if (!shouldStripMsw) return;
      const workerFile = path.join(resolvedOutDir, "mockServiceWorker.js");
      if (fs.existsSync(workerFile)) {
        fs.unlinkSync(workerFile);
      }
    },
  };
}
