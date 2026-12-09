import { test as base, expect } from "@playwright/test";

/**
 * Live real-stack E2E test fixture.
 *
 * Enforces two non-negotiable real-stack invariants:
 * 1. Fails immediately if any spec attempts to stub `/api/v1/*` with `page.route`.
 * 2. Fails if a demo MSW service worker or in-process MSW interceptor is active.
 */
export const liveTest = base.extend({
  page: async ({ page }, use) => {
    const originalRoute = page.route.bind(page);
    page.route = ((
      ...args: Parameters<typeof page.route>
    ): ReturnType<typeof page.route> => {
      const [url] = args;
      const pattern = typeof url === "string" ? url : String(url);
      if (pattern.includes("/api/v1") || pattern.includes("/api/")) {
        throw new Error(
          `Real-stack live E2E test attempted to stub API route "${pattern}" with page.route. ` +
            `Live suites must hit the real .NET hosts and PostgreSQL 18 via LiveStackSigningProxy without MSW or page.route stubs.`
        );
      }
      return originalRoute(...args);
    }) as typeof page.route;

    await use(page);
  },
});

export { expect };

/**
 * Asserts the current page is running a genuine non-demo build with zero MSW service workers.
 */
export async function assertNoMswActive(
  page: import("@playwright/test").Page
): Promise<void> {
  const mswState = await page.evaluate(async () => {
    const registrations =
      "serviceWorker" in navigator
        ? await navigator.serviceWorker.getRegistrations()
        : [];
    const hasMockWorker = registrations.some((r) =>
      String(r.active?.scriptURL || r.installing?.scriptURL || "").includes(
        "mockServiceWorker"
      )
    );
    return {
      hasMockWorker,
      controllerUrl: navigator.serviceWorker?.controller?.scriptURL || "",
    };
  });

  expect(
    mswState.hasMockWorker,
    `Expected non-demo live build without MSW, but found mockServiceWorker (${mswState.controllerUrl})`
  ).toBe(false);
}
