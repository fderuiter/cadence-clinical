import { DefineComponent, DefineSetupFnComponent, SlotsType } from "vue";
import type { ClinicalIconName } from "./icons.js";
import type { CanonicalSignerRole, Part11SigningMeaning } from "./signing.js";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export const ClinicalContextBar: DefineComponent<
  {
    studiesLabel?: string;
    studiesTo?: string | Record<string, any>;
    studyCode?: string;
    studyTo?: string | Record<string, any>;
    siteCode?: string;
    siteLabelPrefix?: string;
    siteTo?: string | Record<string, any>;
    participantCode?: string;
    participantTo?: string | Record<string, any>;
    currentLabel?: string;
    ariaLabel?: string;
  },
  {},
  any
>;

export interface ClinicalGovernanceGateItem {
  key?: string;
  label: string;
  count?: number;
  testId?: string;
}

export interface ClinicalGovernanceBannerProps {
  id?: string;
  status?: "unlocked" | "frozen" | "locked" | "ready" | "blocked" | "loading";
  statusLabel?: string;
  statusTestId?: string;
  summary?: string;
  summaryTestId?: string;
  gates?: ClinicalGovernanceGateItem[];
  gatesTestId?: string;
  blockerCount?: number;
  showBlockerAction?: boolean;
  blockerActionLabel?: string;
  blockerActionId?: string;
  blockerActionTestId?: string;
  blockerDrawerTitle?: string;
  blockerDrawerSubtitle?: string;
  showManageAction?: boolean;
  manageActionLabel?: string;
  manageActionId?: string;
  manageActionTestId?: string;
  manageDrawerTitle?: string;
  manageDrawerSubtitle?: string;
  showExportAction?: boolean;
  exportActionLabel?: string;
  exportActionId?: string;
  exportActionTestId?: string;
  exportDrawerTitle?: string;
  exportDrawerSubtitle?: string;
  modelValue?: string | null;
  activeSheet?: string | null;
  drawerId?: string;
  drawerOverlayId?: string;
  drawerTitle?: string;
  drawerSubtitle?: string;
  drawerSize?: "sm" | "md" | "lg" | "xl" | string;
  drawerDismissible?: boolean;
  closeLabel?: string;
  teleport?: boolean | string;
  mobileBottomSheet?: boolean;
  ariaLabel?: string;
}

export const ClinicalGovernanceBanner: DefineSlotsComponent<
  ClinicalGovernanceBannerProps,
  {
    status?: (props: { status: string; statusLabel: string }) => any;
    summary?: () => any;
    gates?: (props: { gates: ClinicalGovernanceGateItem[] }) => any;
    actions?: (props: {
      activeSheet: string | null;
      openSheet: (sheet: string | null, trigger?: any) => void;
      openBlockers: (event?: Event) => void;
      openLocks: (event?: Event) => void;
      openExport: (event?: Event) => void;
      closeDrawer: () => void;
    }) => any;
    outcome?: () => any;
    blockers?: (props: { close: () => void }) => any;
    locks?: (props: { close: () => void }) => any;
    export?: (props: { close: () => void }) => any;
    drawer?: (props: { activeSheet: string | null; close: () => void }) => any;
  },
  {
    openSheet: (sheet: string | null, trigger?: any) => void;
    openBlockers: (event?: Event) => void;
    openLocks: (event?: Event) => void;
    openExport: (event?: Event) => void;
    closeDrawer: () => void;
    currentSheet: import("vue").ComputedRef<string | null>;
  }
>;

export const ClinicalFormField: DefineComponent<
  {
    field: any;
    modelValue?: string | number;
    query?: any;
    error?: string | null;
    lookupStatus?: {
      status: "none" | "loading" | "valid" | "invalid" | "degraded";
      message?: string;
    } | null;
  },
  {},
  any
>;

export interface ClinicalSelectOption {
  value: string | number;
  label?: string;
  disabled?: boolean;
}

export const ClinicalInput: DefineSlotsComponent<
  {
    id: string;
    label: string;
    modelValue?: string | number;
    type?: string;
    as?: "input" | "select" | "textarea" | string;
    options?: Array<ClinicalSelectOption | string | number> | null;
    placeholder?: string;
    disabled?: boolean;
    readonly?: boolean;
    required?: boolean;
    density?: "comfortable" | "compact" | string;
    hint?: string;
    hideLabel?: boolean;
    showQueryFlag?: boolean;
    rows?: number | string;
    min?: number | string | null;
    max?: number | string | null;
    step?: number | string | null;
    maxlength?: number | string | null;
    autocomplete?: string;
    inputmode?: string;
    tabularNums?: boolean;
    list?: string;
    name?: string;
    ariaLabel?: string;
    ariaDescribedby?: string;
    extraClass?: string;
    labelClass?: string | any[] | Record<string, boolean>;
    controlClass?: string | any[] | Record<string, boolean>;
    controlAttrs?: Record<string, any>;
    query?: any;
    gridSpan?: number | string;
    error?: string | null;
    attributes?: Record<string, any>;
    canManageQueries?: boolean;
    queryLabel?: string;
    "onUpdate:modelValue"?: (value: any) => void;
    onInput?: (value: any, event?: Event) => void;
    onChange?: (value: any, target?: HTMLElement) => void;
    onBlur?: (event: FocusEvent) => void;
    onKeydown?: (event: KeyboardEvent) => void;
    onKeyup?: (event: KeyboardEvent) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
    "after-input"?: (props: Record<string, never>) => any;
  }
>;

export const ClinicalRadioGroup: DefineComponent<
  {
    id: string;
    label: string;
    options?: any[];
    modelValue?: string | number;
    query?: any;
    gridSpan?: number | string;
    error?: string | null;
  },
  {},
  any
>;

export const ClinicalLookupInput: DefineComponent<
  {
    id: string;
    label: string;
    modelValue?: string | number;
    status?: "none" | "loading" | "valid" | "invalid" | "degraded";
    statusMessage?: string;
    gridSpan?: number | string;
    error?: string | null;
    query?: any;
    attributes?: Record<string, any>;
  },
  {},
  any
>;

export const ClinicalQueryFlag: DefineComponent<
  {
    id: string;
    query?: any;
    isOpen?: boolean;
    fieldLabel?: string;
  },
  {},
  any
>;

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

export const ClinicalIconButton: DefineSlotsComponent<
  {
    label: string;
    icon?: ClinicalIconName | (string & {});
    type?: "button" | "submit" | "reset";
    variant?: "unstyled" | "ghost" | "secondary" | "danger";
    size?: "sm" | "md" | "lg";
    disabled?: boolean;
    title?: string;
  },
  {
    default?: (props: Record<string, never>) => any;
  }
>;

export const ClinicalDropzone: DefineSlotsComponent<
  {
    inputId?: string;
    accept?: string;
    multiple?: boolean;
    disabled?: boolean;
    hasSelection?: boolean;
    icon?: string;
    promptText?: string;
    hintText?: string;
    buttonLabel?: string;
    buttonContext?: string;
    buttonClass?: string;
    inputAriaLabel?: string;
    describedBy?: string;
    removable?: boolean;
    removeLabel?: string;
    removeContext?: string;
    removeButtonClass?: string;
  },
  {
    prompt?: (props: Record<string, never>) => any;
    hint?: (props: Record<string, never>) => any;
    selected?: (props: Record<string, never>) => any;
    actions?: (props: {
      openFilePicker: () => void;
      resetInput: () => void;
    }) => any;
  }
>;

export const ClinicalQueryPanel: DefineComponent<
  {
    id: string;
    query?: any;
    label: string;
  },
  {},
  any
>;

export const ModalErrorAlert: DefineComponent<
  {
    error?: any;
    errorMessage?: string;
    title?: string;
    retryLabel?: string;
    dismissLabel?: string;
    showRetry?: boolean;
    showDismiss?: boolean;
    onRetry?: (...args: any[]) => void;
    onDismiss?: (...args: any[]) => void;
    id?: string;
  },
  {},
  any
>;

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

export const ClinicalModal: DefineSlotsComponent<
  {
    modelValue?: boolean;
    isOpen?: boolean;
    open?: boolean;
    title?: string;
    ariaLabel?: string;
    ariaLabelledby?: string;
    ariaDescribedby?: string;
    size?: "sm" | "md" | "lg" | "xl" | string;
    role?: "dialog" | "alertdialog" | string;
    dismissible?: boolean;
    closeOnBackdrop?: boolean;
    initialFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string
      | null;
    restoreFocus?:
      | boolean
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string;
    fallbackFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string
      | null;
    teleport?: boolean | string;
    id?: string;
    overlayId?: string;
    dialogClass?: string | any[] | Record<string, boolean>;
    backdropClass?: string | any[] | Record<string, boolean>;
    headerClass?: string | any[] | Record<string, boolean>;
    bodyClass?: string | any[] | Record<string, boolean>;
    footerClass?: string | any[] | Record<string, boolean>;
    closeLabel?: string;
    showHeader?: boolean;
    showClose?: boolean;
    showFooter?: boolean;
    keepMounted?: boolean;
  },
  {
    default?: (props: Record<string, never>) => any;
    header?: (props: { titleId: string; close: () => void }) => any;
    footer?: (props: { close: () => void }) => any;
  },
  {
    dialogRef: HTMLElement | null;
  }
>;

export const ClinicalDrawer: DefineSlotsComponent<
  {
    modelValue?: boolean;
    isOpen?: boolean;
    open?: boolean;
    docked?: boolean;
    desktopMode?: "modal" | "docked" | string;
    keepMounted?: boolean;
    title?: string;
    subtitle?: string;
    ariaLabel?: string;
    ariaLabelledby?: string;
    id?: string;
    overlayId?: string;
    overlayClass?: string | any[] | Record<string, boolean>;
    panelClass?: string | any[] | Record<string, boolean>;
    panelTag?: "div" | "aside" | string;
    bodyClass?: string | any[] | Record<string, boolean>;
    position?: "right" | "left" | "bottom" | string;
    mobileBottomSheet?: boolean;
    size?: "sm" | "md" | "lg" | "xl" | string;
    role?: "dialog" | "alertdialog" | string;
    dismissible?: boolean;
    closeOnBackdrop?: boolean;
    teleport?: boolean | string;
    initialFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string
      | null;
    restoreFocus?:
      | boolean
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string;
    fallbackFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | string
      | null;
    closeLabel?: string;
    showHeader?: boolean;
  },
  {
    default?: (props: Record<string, never>) => any;
    header?: (props: { titleId: string; close: () => void }) => any;
    footer?: (props: { close: () => void }) => any;
    "after-panel"?: (props: Record<string, never>) => any;
  },
  {
    drawerRef: HTMLElement | null;
  }
>;

export interface ClinicalDataTableColumn {
  key: string;
  label: string;
  sortable?: boolean;
  rowHeader?: boolean;
  sticky?: "left" | "right" | (string & {});
  cardRole?:
    | "select"
    | "identifier"
    | "title"
    | "status"
    | "actions"
    | "field"
    | "hidden"
    | (string & {});
  mono?: boolean;
  fullWidth?: boolean;
  align?: "left" | "right" | "center" | string;
  headerClass?: string | any[] | Record<string, boolean>;
  cellClass?: string | any[] | Record<string, boolean>;
}

export interface ClinicalRecordCardField {
  key: string;
  label: string;
  value?: any;
  mono?: boolean;
  numeric?: boolean;
  align?: "left" | "right" | "center" | string;
  fullWidth?: boolean;
}

export const ClinicalRecordCard: DefineSlotsComponent<
  {
    density?: "compact" | "comfortable" | "touch" | string;
    identifier?: string;
    nodeRef?: string | EntityLinkNodeRef | null;
    title?: string;
    subtitle?: string;
    status?: string;
    fields?: ClinicalRecordCardField[];
    masked?: boolean;
    maskedMessage?: string;
    selected?: boolean;
    interactive?: boolean;
    cardId?: string;
    cardClass?: string | any[] | Record<string, boolean>;
    cardAttrs?: Record<string, any> | null;
    onSelect?: (event: Event) => void;
    "onCard-click"?: (event: Event) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
    select?: (props: Record<string, never>) => any;
    identifier?: (props: Record<string, never>) => any;
    title?: (props: Record<string, never>) => any;
    subtitle?: (props: Record<string, never>) => any;
    status?: (props: Record<string, never>) => any;
    masked?: (props: Record<string, never>) => any;
    "after-body"?: (props: Record<string, never>) => any;
    footer?: (props: Record<string, never>) => any;
    actions?: (props: Record<string, never>) => any;
    [fieldSlot: `field-${string}`]: (props: {
      field: ClinicalRecordCardField;
      value: any;
    }) => any;
  }
>;

export const ClinicalDataTable: DefineSlotsComponent<
  {
    columns: ClinicalDataTableColumn[];
    data: any[];
    pageSize?: number;
    selectable?: boolean;
    title?: string;
    headingLevel?: "h2" | "h3" | "h4" | string;
    caption?: string;
    hideHeader?: boolean;
    captionVisible?: boolean;
    labelledBy?: string;
    ariaLabel?: string;
    virtualRowCount?: number;
    ariaBusy?: boolean;
    plain?: boolean;
    density?: "compact" | "comfortable" | "touch" | string;
    mobileMode?: "auto" | "cards" | "scroll" | "table" | string;
    mobileBreakpoint?: number;
    stickyHeader?: boolean;
    interactiveRows?: boolean;
    containerClass?: string | any[] | Record<string, boolean>;
    wrapperClass?: string | any[] | Record<string, boolean>;
    wrapperTestId?: string;
    tableId?: string;
    tableClass?: string | any[] | Record<string, boolean>;
    tableTestId?: string;
    tbodyId?: string;
    rowKey?: string | ((row: any, index: number) => string | number);
    rowId?: (row: any, index: number) => string | undefined;
    rowClass?:
      | string
      | ((
          row: any,
          index: number
        ) => string | any[] | Record<string, boolean> | undefined);
    rowAttrs?: (
      row: any,
      index: number
    ) => Record<string, string | number | boolean | undefined> | undefined;
    selectedRowKeys?: any[] | null;
    emptyMessage?: string;
    isRowMasked?: (row: any, index: number) => boolean;
    externalPagination?: boolean;
    page?: number | null;
    totalRecords?: number | null;
    hasMore?: boolean;
    loadingMore?: boolean;
    loadMoreLabel?: string;
    loadMoreId?: string;
    externalSort?: boolean;
    initialSortKey?: string;
    initialSortOrder?: "asc" | "desc" | string;
    onSelect?: (selectedKeys: any[]) => void;
    "onRow-click"?: (row: any) => void;
    "onPage-change"?: (page: number) => void;
    "onLoad-more"?: () => void;
    "onSort-change"?: (payload: { key: string; order: string }) => void;
  },
  {
    [headSlot: `head-${string}`]: (props: {
      column: ClinicalDataTableColumn;
    }) => any;
    [cellSlot: `cell-${string}`]: (props: {
      row: any;
      value: any;
      index: number;
      isCardView?: boolean;
    }) => any;
    "header-actions"?: (props: Record<string, never>) => any;
    "header-select"?: (props: Record<string, never>) => any;
    "masked-row"?: (props: { row: any; index: number; colSpan: number }) => any;
    "after-row"?: (props: {
      row: any;
      index: number;
      colSpan: number;
      isCardView: boolean;
    }) => any;
    "card-footer"?: (props: { row: any; index: number }) => any;
    empty?: (props: Record<string, never>) => any;
    pagination?: (props: {
      currentPage: number;
      totalPages: number;
      totalRecords: number;
      goToPage: (page: number) => void;
    }) => any;
  }
>;

export interface ClinicalAnchorLinkActivatePayload {
  targetId: string;
  href: string;
  event: MouseEvent;
}

export const ClinicalAnchorLink: DefineSlotsComponent<
  {
    href: string;
    scrollIfOffscreen?: boolean;
    fallbackTargets?: Array<
      string | HTMLElement | (() => HTMLElement | null) | null | undefined
    >;
    onActivate?: (payload: ClinicalAnchorLinkActivatePayload) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
  }
>;

export const ClinicalFieldLayout: DefineSlotsComponent<
  {
    id: string;
    label: string;
    query?: any;
    gridSpan?: number | string;
    error?: string | null;
    attributes?: Record<string, any>;
    tag?: string;
    extraClass?: string;
    labelClass?: string | any[] | Record<string, boolean>;
    canManageQueries?: boolean;
    queryLabel?: string;
    density?: "comfortable" | "compact" | string;
    required?: boolean;
    hint?: string;
    hideLabel?: boolean;
    showQueryFlag?: boolean;
  },
  {
    default?: (props: {
      id: string;
      error?: string | null;
      errorId: string;
      hintId?: string;
      describedBy?: string;
      hasError: boolean;
    }) => any;
    "after-input"?: (props: Record<string, never>) => any;
  }
>;

export const MediaPlayer: DefineComponent<
  {
    src: string;
    mimeType?: string;
    title?: string;
    isWatermarked?: boolean;
    watermarkText?: string;
    autoplay?: boolean;
    initialZoom?: number;
  },
  {},
  any
>;

export const SignOutConfirmModal: DefineComponent<
  {
    modelValue?: boolean;
    open?: boolean;
    title?: string;
    description?: string;
    stayLabel?: string;
    confirmLabel?: string;
    id?: string;
    teleport?: boolean | string;
    onConfirm?: () => void;
    onCancel?: () => void;
  },
  {},
  any
>;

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

export interface EntityLinkNodeRef {
  type: string;
  id: string;
  label?: string;
  studyId?: string | null;
  siteId?: string | null;
}

export interface ParsedNodeRef {
  raw: string;
  masked: boolean;
  kind: string;
  kindLabel: string;
  id: string | null;
  version: number | null;
  maskReason: string | null;
  shortRef: string;
  displayLabel: string;
}

export const EntityLink: DefineSlotsComponent<
  {
    nodeRef?: string | EntityLinkNodeRef | null;
    entityType?: string;
    entityId?: string;
    label?: string;
    srContext?: string;
    href?: string;
    preventNavigation?: boolean;
    tabular?: boolean;
    compact?: boolean;
    showCode?: boolean;
    onPeek?: (payload: any) => void;
    onSelect?: (payload: any) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
  }
>;

export const ClinicalExplanation: DefineComponent<
  {
    explanation?: Record<string, any> | null;
    fallbackReason?: string;
    code?: string;
    compact?: boolean;
    onPeek?: (payload: any) => void;
  },
  {},
  any
>;

export const ClinicalGatedAction: DefineSlotsComponent<
  {
    permitted?: boolean;
    explanation?: Record<string, any> | null;
    reason?: string;
    code?: string;
    label?: string;
    whyLabel?: string;
    inline?: boolean;
    defaultExpanded?: boolean;
    onAction?: () => void;
    onPeek?: (payload: any) => void;
  },
  {
    default?: (props: {
      disabled: boolean;
      permitted: boolean;
      ariaDisabled?: "true";
      explanationId?: string;
    }) => any;
  }
>;

export const ClinicalIcon: DefineComponent<
  {
    name?: ClinicalIconName | (string & {});
    size?: 16 | 20 | number | string;
  },
  {},
  any
>;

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

export function parseNodeRef(raw: string): ParsedNodeRef;
export function stripRawPermissionTokens(text: string): string;
export function registerEntityPeekHandler(
  handler: (payload: Record<string, any>) => void
): () => void;
export function openEntityPeek(
  nodeRef: string,
  context?: Record<string, any>
): boolean;

export type Part11SigningAvailability =
  { canSign: true } | { canSign: false; reason: string; actionLabel?: string };

export interface Part11AttestationContext {
  recordTitle: string;
  recordType?: string;
  recordVersion: string;
  recordScope?: string;
  siteTimezone?: string;
  authenticatedSigner: { fullName: string; username: string };
  verifiedRole: CanonicalSignerRole | "Participant";
  meaningOptions: ReadonlyArray<Part11SigningMeaning>;
  allowRoleSelection?: boolean;
  availability?: Part11SigningAvailability;
}

export interface ClinicalSignatureSubmitPayload {
  username: string;
  password: string;
  totp: string | null;
  signerName: string;
  signerRole: string;
  meaningCode: string;
  meaningLabel: string;
  customReason?: string;
}

export const ClinicalSignatureModal: DefineComponent<
  {
    isOpen: boolean;
    attestation: Part11AttestationContext;
    id?: string;
    title?: string;
    closeLabel?: string;
    busy?: boolean;
    error?: string | Error | null;
    teleport?: boolean | string;
    restoreFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | HTMLElement
      | string
      | null;
    fallbackFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | HTMLElement
      | string
      | null;
    backdropClass?: string;
    showTotp?: boolean;
    credentialMode?: "password" | "pin";
    allowCustomReason?: boolean;
    customReasonLabel?: string;
    defaultMeaningCode?: string;
    attestationTimestamp?: Date | string | number;
    allowLegacyIdentityEdit?: boolean;
    showLegacyUsername?: boolean;
    showLegacyRoleSelect?: boolean;
    onSubmit?: (payload: ClinicalSignatureSubmitPayload) => void;
    onCancel?: () => void;
    onRetry?: () => void;
    "onDismiss-error"?: () => void;
    "onUnavailable-action"?: () => void;
  },
  {},
  any
>;

export interface ClinicalTimestampProps {
  value?: string | null;
  timeZone?: string | null;
  sourceOffsetMinutes?: number | null;
  label?: string;
  occurredAt?: string | null;
  occurredTimeZone?: string | null;
  occurredOffsetMinutes?: number | null;
  occurredLabel?: string;
  recordedAt?: string | null;
  recordedTimeZone?: string | null;
  recordedOffsetMinutes?: number | null;
  recordedLabel?: string;
  locale?: string;
  includeSeconds?: boolean;
  showSourceOffset?: boolean;
  fallback?: string;
}

export const ClinicalTimestamp: DefineComponent<
  ClinicalTimestampProps,
  {},
  any
>;
