import { encodeChangeReason } from "./changeReason";
import { ApiError, createOpenApiClient, unwrapResponse } from "./client";
import type { components, paths } from "./generated/tickets";
import {
  requestStepUpSignature,
  type StepUpSignatureResponse,
} from "./signatureVerification";
import { isDemoBuild } from "../utils/demoMode.js";

/**
 * Typed client for the .NET Tickets service, generated from docs/openapi/tickets_openapi.json.
 */
type Schemas = components["schemas"];

export type TicketResponse = Schemas["Tickets_TicketResponseDto"];
export type CreateTicketRequest = Schemas["Tickets_CreateTicketRequestDto"];
export type TicketCommentResponse = Schemas["Tickets_TicketCommentResponseDto"];
export type CreateTicketCommentRequest =
  Schemas["Tickets_CreateTicketCommentRequestDto"];
export type TransitionTicketRequest =
  Schemas["Tickets_TransitionTicketRequestDto"];
export type SignTicketRequest = Schemas["Tickets_SignTicketRequestDto"];
export type TicketAuditEntry = Schemas["Tickets_TicketAuditEntryDto"];

export interface TicketStepUpVerificationParams {
  ticketId: string;
  username: string;
  password: string;
  totp?: string | null;
}

export interface ListTicketsQuery {
  status?: string;
  category?: string;
  priority?: string;
  gxp_severity?: string;
  assigned_queue?: string;
  study_id?: string;
  site_id?: string;
  subject_id?: string;
  search?: string;
  limit?: number;
  offset?: number;
}

import {
  ALLOWED_INTERNAL_TICKET_ROUTE_SEGMENTS,
  createSimulatedDemoTicket,
  routeDemoTicketQueue,
  validateDemoTicketNoDirectPii,
  validateTicketSourceRouteAllowlist,
} from "./tickets/validationAndSimulation";

export {
  ALLOWED_INTERNAL_TICKET_ROUTE_SEGMENTS,
  routeDemoTicketQueue,
  validateDemoTicketNoDirectPii,
  validateTicketSourceRouteAllowlist,
};

const client = createOpenApiClient<paths>();

export const ticketsApi = {
  /**
   * Submits a new support ticket (POST /api/v1/tickets) with mandatory X-Change-Reason.
   * Outside demo mode every failure throws so no unpersisted GxP ticket is ever reported as saved.
   * In demo mode, if the MSW handler or backend is unreachable (e.g. offline static/unit contexts),
   * falls back to a clearly marked SIM-* session ticket while still enforcing PII validation.
   */
  async createTicket(
    payload: CreateTicketRequest,
    reasonForChange: string
  ): Promise<TicketResponse> {
    const trimmedReason = (reasonForChange || "").trim();
    if (!trimmedReason) {
      throw new ApiError(
        "X-Change-Reason justification is required to create a support ticket.",
        400,
        "Bad Request"
      );
    }

    try {
      return await unwrapResponse(
        client.POST("/api/v1/tickets", {
          body: payload,
          headers: {
            "X-Change-Reason": encodeChangeReason(trimmedReason),
          },
        })
      );
    } catch (err) {
      const status = (err as { status?: number | null })?.status;
      if (isDemoBuild() && (!status || status === 404 || status >= 500)) {
        return createSimulatedDemoTicket(payload, trimmedReason);
      }
      throw err;
    }
  },

  /** Lists support tickets visible within the caller's RBAC and study/site scope (GET /api/v1/tickets). */
  async listTickets(query: ListTicketsQuery = {}): Promise<TicketResponse[]> {
    const resp = await unwrapResponse(
      client.GET("/api/v1/tickets", {
        params: {
          query: {
            status: query.status,
            category: query.category,
            priority: query.priority,
            gxp_severity: query.gxp_severity,
            assigned_queue: query.assigned_queue,
            study_id: query.study_id,
            site_id: query.site_id,
            subject_id: query.subject_id,
            search: query.search,
            limit: query.limit,
            offset: query.offset,
          },
        },
      })
    );
    return Array.isArray(resp) ? resp : [];
  },

  /** Retrieves a single support ticket by UUID or reference code (GET /api/v1/tickets/{ticket_id}). */
  getTicket(ticketId: string): Promise<TicketResponse> {
    return unwrapResponse(
      client.GET("/api/v1/tickets/{ticket_id}", {
        params: { path: { ticket_id: ticketId } },
      })
    );
  },

  /** Lists comments visible to the caller on a ticket (GET /api/v1/tickets/{ticket_id}/comments). */
  async listComments(ticketId: string): Promise<TicketCommentResponse[]> {
    const resp = await unwrapResponse(
      client.GET("/api/v1/tickets/{ticket_id}/comments", {
        params: { path: { ticket_id: ticketId } },
      })
    );
    return Array.isArray(resp) ? resp : [];
  },

  /** Posts a comment on a ticket with mandatory X-Change-Reason (POST /api/v1/tickets/{ticket_id}/comments). */
  createComment(
    ticketId: string,
    payload: CreateTicketCommentRequest,
    reasonForChange: string
  ): Promise<TicketCommentResponse> {
    const trimmedReason = (reasonForChange || "").trim();
    if (!trimmedReason) {
      throw new ApiError(
        "X-Change-Reason justification is required to post a ticket comment.",
        400,
        "Bad Request"
      );
    }
    return unwrapResponse(
      client.POST("/api/v1/tickets/{ticket_id}/comments", {
        params: { path: { ticket_id: ticketId } },
        body: payload,
        headers: {
          "X-Change-Reason": encodeChangeReason(trimmedReason),
        },
      })
    );
  },

  /** Transitions ticket workflow status with SLA pause/resume and mandatory X-Change-Reason (POST /api/v1/tickets/{ticket_id}/transitions). */
  transitionTicket(
    ticketId: string,
    payload: TransitionTicketRequest,
    reasonForChange: string
  ): Promise<TicketResponse> {
    const trimmedReason = (reasonForChange || "").trim();
    if (!trimmedReason) {
      throw new ApiError(
        "X-Change-Reason justification is required to transition a ticket.",
        400,
        "Bad Request"
      );
    }
    return unwrapResponse(
      client.POST("/api/v1/tickets/{ticket_id}/transitions", {
        params: { path: { ticket_id: ticketId } },
        body: payload,
        headers: {
          "X-Change-Reason": encodeChangeReason(trimmedReason),
        },
      })
    );
  },

  /** Requests a single-use 21 CFR Part 11 step-up signature token for signing a resolved ticket (POST /api/v1/auth/signature-verification). */
  verifyTicketSignature({
    ticketId,
    username,
    password,
    totp,
  }: TicketStepUpVerificationParams): Promise<StepUpSignatureResponse> {
    const action = `/api/v1/tickets/${encodeURIComponent(ticketId)}/sign`;
    return requestStepUpSignature<StepUpSignatureResponse>({
      username,
      password: password || "",
      totp: totp || undefined,
      action,
      semanticAction: "tickets.ticket.sign",
    });
  },

  /** Captures an authoritative 21 CFR Part 11 electronic signature on a resolved ticket (POST /api/v1/tickets/{ticket_id}/sign). */
  signTicket(
    ticketId: string,
    payload: SignTicketRequest,
    sigToken: string,
    reasonForChange: string
  ): Promise<TicketResponse> {
    const trimmedReason = (reasonForChange || "").trim();
    if (!trimmedReason) {
      throw new ApiError(
        "X-Change-Reason justification is required to sign a ticket.",
        400,
        "Bad Request"
      );
    }
    const trimmedToken = (sigToken || "").trim();
    if (!trimmedToken) {
      throw new ApiError(
        "Step-up X-Sig-Token is required for 21 CFR Part 11 electronic signatures.",
        401,
        "Unauthorized"
      );
    }
    return unwrapResponse(
      client.POST("/api/v1/tickets/{ticket_id}/sign", {
        params: { path: { ticket_id: ticketId } },
        body: payload,
        headers: {
          "X-Sig-Token": trimmedToken,
          "X-Change-Reason": encodeChangeReason(trimmedReason),
        },
      })
    );
  },

  /** Lists Merkle-chained 21 CFR Part 11 audit trail entries for a ticket (GET /api/v1/tickets/{ticket_id}/audit-trail). */
  async getAuditTrail(ticketId: string): Promise<TicketAuditEntry[]> {
    const resp = await unwrapResponse(
      client.GET("/api/v1/tickets/{ticket_id}/audit-trail", {
        params: { path: { ticket_id: ticketId } },
      })
    );
    return Array.isArray(resp) ? resp : [];
  },
};
