import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export const EmptyState: DefineSlotsComponent<
  {
    icon?: string;
    title?: string;
    message?: string;
    actionText?: string;
  },
  {
    default?: (props: Record<string, never>) => any;
    icon?: (props: Record<string, never>) => any;
    action?: (props: Record<string, never>) => any;
  }
>;
