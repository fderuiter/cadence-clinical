import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/kernel";

const loadRouteTransport = () => import("./entitlements.transport");

type KernelSchemas = components["schemas"];

export type KernelEntitlements =
  KernelSchemas["Kernel_KernelEntitlementsResponse"];
export type KernelSubscriptionScoping =
  KernelSchemas["Kernel_KernelSubscriptionScopingResponse"];
export type KernelTrialOnboardingRequest =
  KernelSchemas["Kernel_KernelTrialOnboardingRequest"];
export type KernelTrialOnboardingResponse =
  KernelSchemas["Kernel_KernelTrialOnboardingResponse"];
export type KernelUpgradeSubscriptionRequest =
  KernelSchemas["Kernel_KernelUpgradeSubscriptionRequest"];
export type KernelActivateSubscriptionRequest =
  KernelSchemas["Kernel_KernelActivateSubscriptionRequest"];

const entitlementsClient = createOpenApiClient<paths>();

function requestKernelEntitlements(): Promise<KernelEntitlements> {
  return unwrapResponse(entitlementsClient.GET("/api/v1/kernel/entitlements"));
}

type EntitlementsFacade = {
  entitlements: () => Promise<KernelEntitlements>;
};

let boundEntitlementsFacade: EntitlementsFacade | null = null;
let delegatingToFacade = false;

export function bindKernelEntitlementsFacade(facade: EntitlementsFacade): void {
  boundEntitlementsFacade = facade;
}

export const kernelEntitlementsApi = {
  /** Reads the caller's resolved kernel tenant commercial subscription tier and enabled product families. */
  entitlements(): Promise<KernelEntitlements> {
    if (
      !delegatingToFacade &&
      boundEntitlementsFacade &&
      boundEntitlementsFacade.entitlements !==
        kernelEntitlementsApi.entitlements
    ) {
      delegatingToFacade = true;
      try {
        return boundEntitlementsFacade.entitlements();
      } finally {
        delegatingToFacade = false;
      }
    }
    return requestKernelEntitlements();
  },

  /** Provisions or idempotently replays the authenticated OIDC caller's self-service trial workspace. */
  bootstrapTrial(
    ...args: Parameters<
      typeof import("./entitlements.transport").executeBootstrapTrial
    >
  ): ReturnType<
    typeof import("./entitlements.transport").executeBootstrapTrial
  > {
    return loadRouteTransport().then((mod) =>
      mod.executeBootstrapTrial(...args)
    );
  },

  /** Switches the caller's tenant commercial subscription tier in place while preserving an active trial window (POST /api/v1/kernel/entitlements/tier). */
  upgradeSubscriptionTier(
    ...args: Parameters<
      typeof import("./entitlements.transport").executeUpgradeSubscriptionTier
    >
  ): ReturnType<
    typeof import("./entitlements.transport").executeUpgradeSubscriptionTier
  > {
    return loadRouteTransport().then((mod) =>
      mod.executeUpgradeSubscriptionTier(...args)
    );
  },

  /** Activates or upgrades the caller's tenant commercial subscription with validated study scoping and billing confirmation (POST /api/v1/kernel/entitlements/activate). */
  activateSubscription(
    ...args: Parameters<
      typeof import("./entitlements.transport").executeActivateSubscription
    >
  ): ReturnType<
    typeof import("./entitlements.transport").executeActivateSubscription
  > {
    return loadRouteTransport().then((mod) =>
      mod.executeActivateSubscription(...args)
    );
  },
};
