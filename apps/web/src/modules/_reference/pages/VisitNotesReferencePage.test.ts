import { flushPromises, mount } from "@vue/test-utils";
import { expect, it } from "vitest";

import VisitNotesReferencePage from "./VisitNotesReferencePage.vue";

it("saves a valid draft through the reference adapter and shows its revision", async () => {
  const page = mount(VisitNotesReferencePage);
  try {
    await flushPromises();
    await page.get("textarea").setValue("Follow-up completed.");
    expect(page.get("[role=status]").text()).toBe("Unsaved changes");
    await page.get("form").trigger("submit");
    await flushPromises();
    expect(page.get("[role=status]").text().replace(/\s+/g, " ")).toContain(
      "Saved · Revision 2"
    );
  } finally {
    page.unmount();
  }
});
