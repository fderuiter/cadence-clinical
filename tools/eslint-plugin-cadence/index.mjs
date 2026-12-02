import { noHardcodedPermissions } from "./no-hardcoded-permissions.mjs";
import { noServerStateInPinia } from "./no-server-state-in-pinia.mjs";
import { noUnapprovedFormControl } from "./no-unapproved-form-control.mjs";
import { noRawIdentifierDisplay } from "./no-raw-identifier-display.mjs";

export default {
  meta: { name: "eslint-plugin-cadence" },
  rules: {
    "no-hardcoded-permissions": noHardcodedPermissions,
    "no-server-state-in-pinia": noServerStateInPinia,
    "no-unapproved-form-control": noUnapprovedFormControl,
    "no-raw-identifier-display": noRawIdentifierDisplay,
  },
};
