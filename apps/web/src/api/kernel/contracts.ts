import type {
  components as KernelCoreComponents,
  paths as KernelCorePaths,
} from "../generated/kernel";
import type {
  components as KernelGovernanceComponents,
  paths as KernelGovernancePaths,
} from "../generated/kernel_governance";
import type {
  components as KernelIdentityComponents,
  paths as KernelIdentityPaths,
} from "../generated/kernel_identity";
import type {
  components as KernelLocksComponents,
  paths as KernelLocksPaths,
} from "../generated/kernel_locks";
import type {
  components as KernelObservationsComponents,
  paths as KernelObservationsPaths,
} from "../generated/kernel_observations";
import type {
  components as KernelProposalsComponents,
  paths as KernelProposalsPaths,
} from "../generated/kernel_proposals";
import type {
  components as KernelTrustComponents,
  paths as KernelTrustPaths,
} from "../generated/kernel_trust";
import type {
  components as KernelValidationComponents,
  paths as KernelValidationPaths,
} from "../generated/kernel_validation";

/** Combined OpenAPI paths across all 8 partitioned Clinical Kernel bounded-context contracts. */
export type KernelPaths = KernelCorePaths &
  KernelGovernancePaths &
  KernelIdentityPaths &
  KernelLocksPaths &
  KernelObservationsPaths &
  KernelProposalsPaths &
  KernelTrustPaths &
  KernelValidationPaths;

/** Combined OpenAPI component schemas across all 8 partitioned Clinical Kernel bounded-context contracts. */
export type KernelSchemas = KernelCoreComponents["schemas"] &
  KernelGovernanceComponents["schemas"] &
  KernelIdentityComponents["schemas"] &
  KernelLocksComponents["schemas"] &
  KernelObservationsComponents["schemas"] &
  KernelProposalsComponents["schemas"] &
  KernelTrustComponents["schemas"] &
  KernelValidationComponents["schemas"];
