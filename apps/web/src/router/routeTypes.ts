import type { RouteRecordRaw } from "vue-router";
import type { CadenceRootProduct } from "./workspaceRoles";

export type DeclSeed = readonly [
  order: number,
  key: string,
  path: string,
  product: CadenceRootProduct,
  roles?: readonly string[],
  requiresI18n?: boolean,
  allowAuthenticatedBase?: boolean,
];

export interface RouteModule {
  readonly routes: readonly RouteRecordRaw[];
  readonly destinationSeeds?: readonly DeclSeed[];
}
