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

registerLogoutCleanup(clearAtlasQueryCache);
registerSessionCacheClearHandler(() => {
  clearAtlasQueryCache();
});
