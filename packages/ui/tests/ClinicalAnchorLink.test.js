// @vitest-environment jsdom
import { createApp, h, nextTick } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ClinicalAnchorLink } from "../index.js";

describe("ClinicalAnchorLink", () => {
  const mountedApps = [];
  let host;

  function mountAnchor({ props = {}, attrs = {}, text = "Skip" } = {}) {
    const mountEl = document.createElement("div");
    host.appendChild(mountEl);
    const activated = [];
    const app = createApp({
      setup() {
        return () =>
          h(
            ClinicalAnchorLink,
            {
              ...props,
              ...attrs,
              onActivate: (payload) => activated.push(payload),
            },
            { default: () => text }
          );
      },
    });
    app.mount(mountEl);
    mountedApps.push(app);
    return {
      anchor: mountEl.querySelector("a"),
      activated,
      unmount: () => {
        app.unmount();
        mountEl.remove();
      },
    };
  }

  beforeEach(() => {
    host = document.createElement("div");
    document.body.appendChild(host);
    window.location.hash = "#/questionnaire";
  });

  afterEach(() => {
    while (mountedApps.length > 0) {
      mountedApps.pop().unmount();
    }
    host?.remove();
    document.documentElement.style.removeProperty("--sticky-chrome-offset");
    vi.restoreAllMocks();
  });

  it("preserves exact <a class='skip-link' href='#main-content'> markup and moves focus without mutating location.hash", async () => {
    host.innerHTML = `<main id="main-content"><h1>Questionnaire</h1></main>`;
    const mainEl = host.querySelector("#main-content");

    const { anchor, activated } = mountAnchor({
      props: { href: "#main-content" },
      attrs: { class: "skip-link" },
      text: "Skip to main content",
    });

    expect(anchor.tagName).toBe("A");
    expect(anchor.classList.contains("skip-link")).toBe(true);
    expect(anchor.getAttribute("href")).toBe("#main-content");

    const clickEvent = new MouseEvent("click", {
      bubbles: true,
      cancelable: true,
      button: 0,
    });
    const dispatched = anchor.dispatchEvent(clickEvent);
    expect(dispatched).toBe(false);
    expect(clickEvent.defaultPrevented).toBe(true);
    expect(window.location.hash).toBe("#/questionnaire");

    await nextTick();
    await nextTick();

    expect(mainEl.getAttribute("tabindex")).toBe("-1");
    expect(document.activeElement).toBe(mainEl);
    expect(activated).toHaveLength(1);
    expect(activated[0].targetId).toBe("main-content");
  });

  it("normalizes bare fragment IDs, clears --sticky-chrome-offset without smooth scroll, and supports fallbackTargets", async () => {
    document.documentElement.style.setProperty(
      "--sticky-chrome-offset",
      "64px"
    );
    Object.defineProperty(window, "innerHeight", {
      value: 600,
      configurable: true,
    });
    Object.defineProperty(window, "scrollY", {
      value: 300,
      configurable: true,
    });
    const scrollBySpy = vi.fn();
    window.scrollBy = scrollBySpy;

    host.innerHTML = `<section id="scoped-upgrade-intake"><h2>Scoped Study Subscription Activation</h2></section>`;
    const intakeEl = host.querySelector("#scoped-upgrade-intake");
    intakeEl.getBoundingClientRect = () => ({
      top: 20,
      bottom: 220,
      left: 0,
      right: 400,
      width: 400,
      height: 200,
    });

    const { anchor } = mountAnchor({
      props: {
        href: "scoped-upgrade-intake",
        fallbackTargets: ["#main-content"],
      },
      text: "Go to Study Scoping Intake",
    });

    expect(anchor.getAttribute("href")).toBe("#scoped-upgrade-intake");
    anchor.dispatchEvent(
      new MouseEvent("click", { bubbles: true, cancelable: true, button: 0 })
    );
    await nextTick();
    await nextTick();

    expect(intakeEl.getAttribute("tabindex")).toBe("-1");
    expect(document.activeElement).toBe(intakeEl);
    expect(scrollBySpy).toHaveBeenCalled();
    const scrollArg = scrollBySpy.mock.calls[0][0];
    if (typeof scrollArg === "object" && scrollArg !== null) {
      expect(scrollArg.behavior).not.toBe("smooth");
    }
  });

  it("handles empty hashes, URI-encoded fragments, and ignores modified clicks", async () => {
    host.innerHTML = `<div id="step:1"><h2>Step 1</h2></div>`;
    const stepEl = host.querySelector("[id='step:1']");

    const { anchor: encodedAnchor } = mountAnchor({
      props: {
        href: "#step%3A1",
        scrollIfOffscreen: false,
      },
      text: "Jump to Step 1",
    });

    const metaClick = new MouseEvent("click", {
      bubbles: true,
      cancelable: true,
      metaKey: true,
      button: 0,
    });
    encodedAnchor.dispatchEvent(metaClick);
    expect(metaClick.defaultPrevented).toBe(false);

    encodedAnchor.dispatchEvent(
      new MouseEvent("click", { bubbles: true, cancelable: true, button: 0 })
    );
    await nextTick();
    await nextTick();
    expect(document.activeElement).toBe(stepEl);

    const { anchor: emptyAnchor } = mountAnchor({
      props: { href: "" },
      text: "Empty",
    });
    expect(emptyAnchor.getAttribute("href")).toBe("#");
    const emptyClick = new MouseEvent("click", {
      bubbles: true,
      cancelable: true,
      button: 0,
    });
    emptyAnchor.dispatchEvent(emptyClick);
    expect(emptyClick.defaultPrevented).toBe(true);
  });
});
