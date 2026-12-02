export interface ClinicalGridColumn {
  readonly key: string;
  readonly label: string;
  readonly numeric?: boolean;
}

export interface ClinicalGridRow {
  readonly key: string;
  readonly label: string;
  readonly cells: Readonly<Record<string, string>>;
}

export interface ClinicalGridPage {
  /** One-based current page. */
  readonly number: number;
  readonly size: number;
  readonly totalRecords: number;
  /** Zero-based offset of the first rendered row in the page, for windowed rendering. */
  readonly windowStart?: number;
}
