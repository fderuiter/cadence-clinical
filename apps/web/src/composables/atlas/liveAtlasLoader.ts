import { isDemoBuild } from "../../utils/demoMode";

export const loadLiveAtlasActions = () =>
  isDemoBuild() ? Promise.resolve(null) : import("./liveAtlasActions");

if (import.meta.env?.MODE === "test") {
  void loadLiveAtlasActions();
}
