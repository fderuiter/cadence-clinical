import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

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
