import { computed, type Ref } from "vue";
import { QueryClient, useQuery } from "@tanstack/vue-query";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import {
  fetchGenericPeek,
  fetchProtocolPeek,
  fetchSitePeek,
  fetchSubjectPeek,
} from "../canvas/entityPeekFetchers";
import type { EntityPeekPayload } from "../canvas/entityPeekFormatters";
import type { EntityPeekCategory } from "../canvas/entityPeekResolver";
import { registerEntityPeekCachePurger } from "./useEntityPeekDrawer";

export {
  formatClinicalTimestampWithZone,
  resolveSiteTimeZone,
  type EntityPeekPayload,
  type GenericPeekData,
  type PeekAccessState,
  type ProtocolPeekData,
  type SiteMonitoringRow,
  type SitePeekData,
  type SubjectAttentionItem,
  type SubjectPeekData,
  type SubjectVisitRow,
} from "../canvas/entityPeekFormatters";

export const ENTITY_PEEK_QUERY_KEY_PREFIX = "entity-peek";

export const entityPeekQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearEntityPeekQueryCache(): void {
  entityPeekQueryClient.removeQueries({
    queryKey: [ENTITY_PEEK_QUERY_KEY_PREFIX],
  });
  entityPeekQueryClient.clear();
}

registerEntityPeekCachePurger(clearEntityPeekQueryCache);
registerLogoutCleanup(clearEntityPeekQueryCache);
registerSessionCacheClearHandler(() => {
  clearEntityPeekQueryCache();
});

export function useEntityPeekQuery(options: {
  nodeRef: Ref<string>;
  category: Ref<EntityPeekCategory>;
  studyCode: Ref<string>;
  fallbackLabel: Ref<string>;
  kindLabel: Ref<string>;
  enabled: Ref<boolean>;
}) {
  return useQuery<EntityPeekPayload>(
    computed(() => ({
      queryKey: [
        ENTITY_PEEK_QUERY_KEY_PREFIX,
        options.category.value,
        options.nodeRef.value,
        options.studyCode.value,
      ] as const,
      enabled: Boolean(options.enabled.value && options.nodeRef.value),
      queryFn: async (): Promise<EntityPeekPayload> => {
        const refValue = options.nodeRef.value;
        const study = options.studyCode.value;
        const label = options.fallbackLabel.value;
        switch (options.category.value) {
          case "subject":
            return {
              category: "subject",
              data: await fetchSubjectPeek(refValue, study, label),
            };
          case "site":
            return {
              category: "site",
              data: await fetchSitePeek(refValue, study, label),
            };
          case "protocol":
            return {
              category: "protocol",
              data: await fetchProtocolPeek(refValue, study, label),
            };
          default:
            return {
              category: "generic",
              data: await fetchGenericPeek(
                refValue,
                study,
                label,
                options.kindLabel.value
              ),
            };
        }
      },
    })),
    entityPeekQueryClient
  );
}
