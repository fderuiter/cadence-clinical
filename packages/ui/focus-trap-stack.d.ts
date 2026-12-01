export interface FocusTrapStackQueryOptions {
  excludeId?: string | null;
  excludeElement?: HTMLElement | null;
}

export function getTopActiveModalContainer(): HTMLElement | null;

export function hasActiveModalFocusTrap(
  options?: FocusTrapStackQueryOptions
): boolean;

export function getTopActiveTrapEscapeInfo(): {
  active: boolean;
  order: number;
  locked: boolean;
  handlesEscape: boolean;
};

export function isTopTrapEscapeLocked(): boolean;
export function hasActiveFocusTrapWithEscape(): boolean;
