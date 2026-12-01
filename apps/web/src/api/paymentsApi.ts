import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "./client";
import type { components, paths } from "./generated/payments";

type Schemas = components["schemas"];

export type DisburseFundsRequestDto =
  Schemas["Payments_DisburseFundsRequestDto"];
export type IssueCardRequestDto = Schemas["Payments_IssueCardRequestDto"];
export type OcrExtractRequestDto = Schemas["Payments_OcrExtractRequestDto"];
export type ReviewExpenseClaimRequestDto =
  Schemas["Payments_ReviewExpenseClaimRequestDto"];
export type SubmitExpenseClaimRequestDto =
  Schemas["Payments_SubmitExpenseClaimRequestDto"];
export type SubmitW9RequestDto = Schemas["Payments_SubmitW9RequestDto"];
export type VerifyW9RequestDto = Schemas["Payments_VerifyW9RequestDto"];
export type VisitVerificationEventDto =
  Schemas["Payments_VisitVerificationEventDto"];

export interface LaySummaryConfirmReceiptInput {
  subject_id: string;
  study_id: string;
  comprehension_score: number;
  comprehension_feedback: string;
  confirmation_statement: string;
}

export interface LaySummaryCreateInput {
  study_id: string;
  protocol_id: string;
  title: string;
  trial_phase: string;
  therapeutic_area: string;
  sponsor_name: string;
  summary_text: string;
  plain_language_sections: Record<string, string>;
  irb_approval_number: string;
  irb_approval_date: string;
  language: string;
  status: string;
}

const paymentsClient = createOpenApiClient<paths>();

export const paymentsApi = {
  listParticipantWallets(): Promise<unknown[]> {
    return unwrapResponse(
      paymentsClient.GET("/api/v1/payments/participant/wallets")
    ) as unknown as Promise<unknown[]>;
  },

  listStipendRules(studyId?: string): Promise<unknown[]> {
    return unwrapResponse(
      paymentsClient.GET("/api/v1/payments/participant/stipend-rules", {
        params: studyId ? { query: { studyId } } : undefined,
      })
    ) as unknown as Promise<unknown[]>;
  },

  listExpenseClaims(query?: {
    status?: string;
    subjectId?: string;
  }): Promise<unknown[]> {
    return unwrapResponse(
      paymentsClient.GET("/api/v1/payments/participant/expenses", {
        params: query ? { query } : undefined,
      })
    ) as unknown as Promise<unknown[]>;
  },

  listParticipantTransactions(query?: {
    subjectId?: string;
    walletId?: string;
  }): Promise<unknown[]> {
    return unwrapResponse(
      paymentsClient.GET("/api/v1/payments/participant/transactions", {
        params: query ? { query } : undefined,
      })
    ) as unknown as Promise<unknown[]>;
  },

  getWalletTax1099Status(walletId: string): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.GET(
        "/api/v1/payments/participant/wallets/{walletId}/tax-1099-status",
        {
          params: { path: { walletId } },
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  getWalletBalance(walletId: string): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.GET(
        "/api/v1/payments/participant/wallets/{walletId}/balance",
        {
          params: { path: { walletId } },
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  issueReloadableCard(
    walletId: string,
    body: IssueCardRequestDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/wallets/{walletId}/issue-card",
        {
          params: { path: { walletId } },
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  submitWalletW9(
    walletId: string,
    body: SubmitW9RequestDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/wallets/{walletId}/submit-w9",
        {
          params: { path: { walletId } },
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  verifyWalletW9(
    walletId: string,
    body: VerifyW9RequestDto
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/wallets/{walletId}/verify-w9",
        {
          params: { path: { walletId } },
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  extractExpenseReceiptOcr(
    body: OcrExtractRequestDto
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST("/api/v1/payments/participant/expenses/ocr-extract", {
        body,
      })
    ) as unknown as Promise<Record<string, unknown>>;
  },

  ingestVisitVerifiedEvent(
    body: VisitVerificationEventDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/events/visit-verified",
        {
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  submitExpenseClaim(
    body: SubmitExpenseClaimRequestDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST("/api/v1/payments/participant/expenses", {
        body,
      })
    ) as unknown as Promise<Record<string, unknown>>;
  },

  reviewExpenseClaim(
    claimId: string,
    body: ReviewExpenseClaimRequestDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/expenses/{claimId}/review",
        {
          params: { path: { claimId } },
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  disburseWalletFunds(
    walletId: string,
    body: DisburseFundsRequestDto & Record<string, unknown>
  ): Promise<Record<string, unknown>> {
    return unwrapResponse(
      paymentsClient.POST(
        "/api/v1/payments/participant/wallets/{walletId}/disburse",
        {
          params: { path: { walletId } },
          body,
        }
      )
    ) as unknown as Promise<Record<string, unknown>>;
  },

  listLaySummaries(): Promise<Array<Record<string, unknown>>> {
    return requestGatewayJson<Array<Record<string, unknown>>>(
      "/api/v1/payments/lay-summaries"
    );
  },

  listLaySummaryReceipts(
    summaryId: string
  ): Promise<Array<Record<string, unknown>>> {
    return requestGatewayJson<Array<Record<string, unknown>>>(
      `/api/v1/payments/lay-summaries/${encodeURIComponent(summaryId)}/receipts`
    );
  },

  confirmLaySummaryReceipt(
    summaryId: string,
    payload: LaySummaryConfirmReceiptInput
  ): Promise<Record<string, unknown>> {
    return requestGatewayJson<Record<string, unknown>>(
      `/api/v1/payments/lay-summaries/${encodeURIComponent(summaryId)}/confirm-receipt`,
      {
        method: "POST",
        body: payload,
      }
    );
  },

  publishLaySummary(
    payload: LaySummaryCreateInput
  ): Promise<Record<string, unknown>> {
    return requestGatewayJson<Record<string, unknown>>(
      "/api/v1/payments/lay-summaries",
      {
        method: "POST",
        body: payload,
      }
    );
  },
};
