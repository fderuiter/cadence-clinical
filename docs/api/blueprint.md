# blueprint API

Generated from `docs/openapi/blueprint_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/blueprint/amendments/impact` | BlueprintListAmendmentImpacts |  |
| `POST` | `/api/v1/blueprint/amendments/impact` | BlueprintAnalyzeAmendmentImpact |  |
| `GET` | `/api/v1/blueprint/compilations` | BlueprintListCompilations |  |
| `POST` | `/api/v1/blueprint/compilations` | BlueprintCompileProtocol |  |
| `GET` | `/api/v1/blueprint/compilations/{buildId}` | BlueprintGetCompilation |  |
| `GET` | `/api/v1/blueprint/compilations/{buildId}/artifacts/{artifactType}` | BlueprintDownloadCompilationArtifact |  |
| `POST` | `/api/v1/blueprint/compilations/{buildId}/promote` | BlueprintPromoteCompilation |  |
| `POST` | `/api/v1/blueprint/rules/preview` | BlueprintPreviewRule |  |
| `POST` | `/api/v1/blueprint/rules/validate` | BlueprintValidateRule |  |
| `POST` | `/api/v1/blueprint/specifications/validate` | BlueprintValidateSpecification |  |
| `POST` | `/api/v1/blueprint/terminology/compatibility` | BlueprintCheckTerminologyCompatibility |  |
| `GET` | `/api/v1/blueprint/terminology/search` | BlueprintSearchTerminology |  |
