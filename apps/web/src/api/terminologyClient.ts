import { encodeChangeReason } from "./changeReason";
import { unwrapResponse } from "./client";
import { openApiClient } from "./legacyClient";
import {
  blueprintApi,
  type BlueprintTerminologyCompatibilityRequest,
  type BlueprintTerminologyCompatibilityResponse,
  type BlueprintTerminologySearchResponse,
} from "./blueprintApi";

export class TerminologyNetworkError extends Error {
  status: number | null;
  statusText: string | null;

  constructor(
    message: string,
    status: number | null = null,
    statusText: string | null = null
  ) {
    super(message);
    this.name = "TerminologyNetworkError";
    this.status = status;
    this.statusText = statusText;
  }
}

export interface SearchTerminologyOptions {
  fromRecord?: number;
  pageSize?: number;
  changeReason?: string;
}

export const terminologyClient = {
  async validateSingleCode(
    code: string,
    options: { changeReason?: string } = {}
  ) {
    if (!code || !code.trim()) {
      throw new Error("Concept code cannot be empty or whitespace.");
    }

    const changeReason = options.changeReason || "Validate code";

    try {
      return await unwrapResponse(
        openApiClient.GET("/api/v1/terminology/validate/{code}", {
          params: { path: { code } },
          headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
        })
      );
    } catch (error: unknown) {
      const err = error as {
        message?: string;
        status?: number;
        statusText?: string;
      };
      throw new TerminologyNetworkError(
        err.message || "Network error occurred",
        err.status ?? null,
        err.statusText ?? null
      );
    }
  },

  async searchTerminology(
    term: string,
    options: SearchTerminologyOptions = {}
  ) {
    if (!term || !term.trim()) {
      throw new Error("Search term cannot be empty or whitespace.");
    }

    const {
      fromRecord,
      pageSize,
      changeReason = "Search terminology",
    } = options;

    try {
      return await unwrapResponse(
        openApiClient.GET("/api/v1/terminology/search", {
          params: {
            query: {
              term,
              from_record: fromRecord,
              page_size: pageSize,
            },
          },
          headers: { "X-Change-Reason": encodeChangeReason(changeReason) },
        })
      );
    } catch (error: unknown) {
      const err = error as {
        message?: string;
        status?: number;
        statusText?: string;
      };
      throw new TerminologyNetworkError(
        err.message || "Network error occurred",
        err.status ?? null,
        err.statusText ?? null
      );
    }
  },

  async searchBlueprintTerminology(
    term: string,
    options: SearchTerminologyOptions = {}
  ): Promise<BlueprintTerminologySearchResponse> {
    if (!term || !term.trim()) {
      throw new Error("Search term cannot be empty or whitespace.");
    }

    const {
      fromRecord,
      pageSize,
      changeReason = "Blueprint terminology search",
    } = options;

    try {
      const result = await blueprintApi.searchTerminology({
        term: term.trim(),
        fromRecord,
        pageSize,
        reasonForChange: changeReason,
      });
      if (result.service_available === false) {
        throw new TerminologyNetworkError(
          "Terminology service unavailable — certification blocked.",
          503,
          "Service Unavailable"
        );
      }
      return result;
    } catch (error: unknown) {
      if (error instanceof TerminologyNetworkError) {
        throw error;
      }
      const err = error as {
        message?: string;
        status?: number;
        statusText?: string;
      };
      throw new TerminologyNetworkError(
        err.message || "Terminology service unavailable.",
        err.status ?? 503,
        err.statusText ?? "Service Unavailable"
      );
    }
  },

  async checkTerminologyCompatibility(
    request: BlueprintTerminologyCompatibilityRequest,
    options: { changeReason?: string } = {}
  ): Promise<BlueprintTerminologyCompatibilityResponse> {
    const changeReason =
      options.changeReason || "Blueprint terminology compatibility check";

    try {
      const result = await blueprintApi.checkTerminologyCompatibility(
        request,
        changeReason
      );
      if (result.service_available === false) {
        throw new TerminologyNetworkError(
          "Terminology service unavailable — certification blocked.",
          503,
          "Service Unavailable"
        );
      }
      return result;
    } catch (error: unknown) {
      if (error instanceof TerminologyNetworkError) {
        throw error;
      }
      const err = error as {
        message?: string;
        status?: number;
        statusText?: string;
      };
      throw new TerminologyNetworkError(
        err.message || "Terminology compatibility service unavailable.",
        err.status ?? 503,
        err.statusText ?? "Service Unavailable"
      );
    }
  },
};
