import type { DefineComponent } from "vue";

export const ClinicalThemeToggle: DefineComponent<
  {
    id?: string;
    density?: "compact" | "touch";
    variant?: "cycle" | "segmented";
    showLabel?: boolean;
    groupAriaLabel?: string;
    onChange?: (mode: "light" | "dark" | "auto") => void;
  },
  {},
  any
>;
