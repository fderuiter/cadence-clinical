import { QueryClient } from "@tanstack/vue-query";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../../auth/sessionCoordinator.js";

export const ATLAS_QUERY_KEY_PREFIX = "atlas";

export const atlasQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearAtlasQueryCache(): void {
  atlasQueryClient.removeQueries({
    queryKey: [ATLAS_QUERY_KEY_PREFIX],
  });
  atlasQueryClient.clear();
}

export function invalidateAtlasGreenlight(
  studyKey: string,
  siteKey: string
): void {
  void atlasQueryClient.invalidateQueries({
    queryKey: [
      ATLAS_QUERY_KEY_PREFIX,
      "greenlight",
      studyKey.trim(),
      siteKey.trim(),
    ],
  });
  void atlasQueryClient.invalidateQueries({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
  });
}

export function invalidateAtlasCompliance(): void {
  void atlasQueryClient.invalidateQueries({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
  });
  void atlasQueryClient.invalidateQueries({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "greenlight"],
  });
}

export function invalidateAtlasDelegation(
  studyKey: string,
  siteKey: string
): void {
  void atlasQueryClient.invalidateQueries({
    queryKey: [
      ATLAS_QUERY_KEY_PREFIX,
      "delegation",
      studyKey.trim(),
      siteKey.trim(),
    ],
  });
}

export function invalidateAtlasMonitoring(studyKey?: string): void {
  void atlasQueryClient.invalidateQueries({
    queryKey: studyKey?.trim()
      ? [ATLAS_QUERY_KEY_PREFIX, "monitoring", studyKey.trim()]
      : [ATLAS_QUERY_KEY_PREFIX, "monitoring"],
  });
}

registerLogoutCleanup(clearAtlasQueryCache);
registerSessionCacheClearHandler(() => {
  clearAtlasQueryCache();
});
