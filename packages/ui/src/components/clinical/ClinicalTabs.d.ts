import type { DefineComponent } from "vue";

export interface ClinicalTabItem {
  id: string | number;
  label: string;
  badge?: string | number | null;
  disabled?: boolean;
  buttonId?: string;
  panelId?: string;
  buttonClass?: string | any[] | Record<string, boolean>;
  title?: string;
  dataTestid?: string;
}

export const ClinicalTabs: DefineComponent<
  {
    modelValue: string | number;
    tabs: ClinicalTabItem[];
    variant?: "underline" | "pills" | "segmented";
    overflow?: "scroll" | "wrap";
    ariaLabel?: string;
    ariaLabelledby?: string;
    orientation?: "horizontal" | "vertical";
    id?: string;
    idPrefix?: string;
    listClass?: string | any[] | Record<string, boolean>;
    tabClass?: string | any[] | Record<string, boolean>;
    activeTabClass?: string;
    manual?: boolean;
    keepAlivePanels?: boolean;
  },
  {},
  any
>;
