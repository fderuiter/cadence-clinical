import type { FloatingPositionResult } from "../../../composables.js";
import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export const ClinicalPopover: DefineSlotsComponent<
  {
    modelValue?: boolean;
    isOpen?: boolean;
    open?: boolean;
    anchor?:
      | import("vue").Ref<Element | null | undefined>
      | (() => Element | null | undefined)
      | Element
      | null;
    placement?: "bottom" | "top" | string;
    align?: "start" | "center" | "end" | string;
    offset?: number;
    viewportMargin?: number;
    preferredWidth?: number | null;
    minHeight?: number;
    flip?: boolean;
    teleport?: boolean | string;
    id?: string;
    role?: string;
    ariaLabel?: string;
    ariaLabelledby?: string;
    closeOnEscape?: boolean;
    closeOnOutsidePointer?: boolean;
    restoreFocusOnEscape?: boolean;
    hoverBridge?: boolean;
    popoverClass?: string | any[] | Record<string, boolean>;
    "onUpdate:modelValue"?: (value: boolean) => void;
    onClose?: (payload: { reason: "escape" | "outside" | string }) => void;
    onMouseenter?: (event: MouseEvent) => void;
    onMouseleave?: (event: MouseEvent) => void;
    onFocusin?: (event: FocusEvent) => void;
    onFocusout?: (event: FocusEvent) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
  },
  {
    popoverRef: HTMLElement | null;
    scrollRef: HTMLElement | null;
    placement: "bottom" | "top";
    updatePosition: () => FloatingPositionResult;
  }
>;
