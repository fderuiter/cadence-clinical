import type { DefineComponent } from "vue";

export interface ClinicalBreadcrumbItem {
  id?: string;
  label: string;
  href?: string;
  current?: boolean;
  onSelect?: (item: ClinicalBreadcrumbItem, event: MouseEvent) => void;
}

export const ClinicalBreadcrumbs: DefineComponent<
  {
    items?: ClinicalBreadcrumbItem[];
    ariaLabel?: string;
  },
  {},
  any
>;
