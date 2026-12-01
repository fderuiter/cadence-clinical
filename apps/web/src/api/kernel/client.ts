import { createOpenApiClient } from "../client";
import type { paths } from "../generated/kernel";

export const kernelClient = createOpenApiClient<paths>();
