import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export interface ClinicalToastItem {
  id: string | number;
  tone?: "info" | "success" | "warning" | "error" | string;
  variant?: "info" | "success" | "warning" | "error" | string;
  title?: string;
  message?: string;
  action?: { label: string; to: string } | null;
  timeoutMs?: number;
  duration?: number;
}

export const ClinicalToastHost: DefineSlotsComponent<
  {
    toasts?: ClinicalToastItem[];
    ariaLabel?: string;
    dismissLabel?: string;
    clearAllLabel?: string;
    position?: "bottom-right" | "top-right" | string;
    latestToastId?: string;
    manageTimers?: boolean;
    onDismiss?: (id: string | number) => void;
    onAction?: (toast: ClinicalToastItem) => void;
    onPause?: (id: string | number) => void;
    onResume?: (id: string | number) => void;
    onClear?: () => void;
  },
  {
    extra?: (props: { toast: any }) => any;
  }
>;
