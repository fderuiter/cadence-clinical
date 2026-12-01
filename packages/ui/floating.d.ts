export const DEFAULT_VIEWPORT_MARGIN: 12;

export interface VisualViewportBounds {
  left: number;
  top: number;
  width: number;
  height: number;
  right: number;
  bottom: number;
}

export interface FloatingPositionInput {
  anchorRect?: {
    left?: number;
    top?: number;
    right?: number;
    bottom?: number;
    width?: number;
    height?: number;
  } | null;
  floatingSize?: {
    width?: number;
    height?: number;
  } | null;
  viewport?: Partial<VisualViewportBounds>;
  placement?: "bottom" | "top" | string;
  align?: "start" | "center" | "end" | string;
  offset?: number;
  margin?: number;
  flip?: boolean;
  preferredWidth?: number | null;
  minHeight?: number;
}

export interface FloatingPositionResult {
  left: number;
  top: number;
  maxWidth: number;
  maxHeight: number;
  placement: "bottom" | "top";
}

export function getVisualViewportBounds(): VisualViewportBounds;

export function observeVisualViewport(
  onUpdate: () => void,
  options?: { trackScroll?: boolean }
): () => void;

export function computeFloatingPosition(
  options?: FloatingPositionInput
): FloatingPositionResult;
