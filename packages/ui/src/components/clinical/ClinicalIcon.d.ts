import type { ClinicalIconName } from "../../../icons.js";
import type { DefineComponent } from "vue";

export const ClinicalIcon: DefineComponent<
  {
    name?: ClinicalIconName | (string & {});
    size?: 16 | 20 | number | string;
  },
  {},
  any
>;
