// @vitest-environment jsdom
import { describe, it, expect } from "vitest";
import { toBeAccessible } from "../accessibility-matcher.js";
import * as uiBarrel from "../index.js";

describe("ui/vitest accessibility matcher isolation", () => {
  it("excludes toBeAccessible from the root ui runtime barrel", () => {
    expect("toBeAccessible" in uiBarrel).toBe(false);
  });

  it("passes accessible HTML strings and wrapper objects", async () => {
    const htmlResult = await toBeAccessible(
      '<button type="button">Submit Visit</button>'
    );
    expect(htmlResult.pass).toBe(true);
    expect(htmlResult.message()).toContain(
      "no accessibility violations were found"
    );

    const button = document.createElement("button");
    button.type = "button";
    button.textContent = "Confirm Signature";
    const wrapperResult = await toBeAccessible({ element: button });
    expect(wrapperResult.pass).toBe(true);

    // Disabled <Teleport> / Vue 3 Fragment roots expose a Comment anchor as wrapper.element
    const host = document.createElement("div");
    const teleportStart = document.createComment("teleport start");
    const dialog = document.createElement("div");
    dialog.setAttribute("role", "dialog");
    dialog.setAttribute("aria-label", "Electronic Signature Capture Modal");
    const confirmBtn = document.createElement("button");
    confirmBtn.type = "button";
    confirmBtn.textContent = "Verify & Sign";
    dialog.appendChild(confirmBtn);
    host.appendChild(teleportStart);
    host.appendChild(dialog);
    const teleportWrapperResult = await toBeAccessible({
      element: teleportStart,
    });
    expect(teleportWrapperResult.pass).toBe(true);
  });

  it("rejects null or undefined targets with a clear diagnostic", async () => {
    const result = await toBeAccessible(null);
    expect(result.pass).toBe(false);
    expect(result.message()).toContain("received null or undefined");
  });

  it("enforces strictLayoutMode landmarks when requested", async () => {
    const missingLandmarks = await toBeAccessible("<div>Fragment</div>", {
      strictLayoutMode: true,
    });
    expect(missingLandmarks.pass).toBe(false);
    expect(missingLandmarks.message()).toContain("Missing main landmark");
    expect(missingLandmarks.message()).toContain(
      "Missing skip-to-content link"
    );

    const completeShell = await toBeAccessible(
      '<div><a class="skip-link" href="#main-content">Skip to main</a><main id="main-content"><h1>Workspace</h1></main></div>',
      { strictLayoutMode: true }
    );
    expect(completeShell.pass).toBe(true);

    const missingH1Shell = await toBeAccessible(
      '<div><a class="skip-link" href="#main-content">Skip to main</a><main id="main-content"><h2>Workspace</h2></main></div>',
      { strictLayoutMode: true }
    );
    expect(missingH1Shell.pass).toBe(false);
    expect(missingH1Shell.message()).toContain("page-has-heading-one");

    const skippedHeadingShell = await toBeAccessible(
      '<div><a class="skip-link" href="#main-content">Skip to main</a><main id="main-content"><h1>Workspace</h1><h3>Skipped Level</h3></main></div>',
      { strictLayoutMode: true }
    );
    expect(skippedHeadingShell.pass).toBe(false);
    expect(skippedHeadingShell.message()).toContain("heading-order");
  });

  it("keeps page-has-heading-one disabled by default for isolated component fragments while supporting opt-in heading-order", async () => {
    const isolatedFragment = await toBeAccessible(
      '<section aria-label="Panel"><h3>Isolated Widget</h3></section>'
    );
    expect(isolatedFragment.pass).toBe(true);

    const optInSkipped = await toBeAccessible(
      "<div><h2>Section</h2><h4>Skipped Subsection</h4></div>",
      { rules: { "heading-order": { enabled: true } } }
    );
    expect(optInSkipped.pass).toBe(false);
    expect(optInSkipped.message()).toContain("heading-order");
  });

  it("reports axe-core WCAG violations on inaccessible markup", async () => {
    const violationResult = await toBeAccessible('<img src="/chart.png" />');
    expect(violationResult.pass).toBe(false);
    expect(violationResult.message()).toContain("image-alt");
  });
});
