# allocate API

Generated from `docs/openapi/allocate_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/allocate/allocations` | AllocateListBlindedAllocations |  |
| `GET` | `/api/v1/allocate/devices/deficiencies` | AllocateListDeviceDeficiencies |  |
| `POST` | `/api/v1/allocate/devices/deficiencies` | AllocateLogDeviceDeficiency |  |
| `GET` | `/api/v1/allocate/devices/deficiencies/{deficiency_id}` | AllocateGetDeviceDeficiency |  |
| `POST` | `/api/v1/allocate/devices/dispense` | AllocateDispenseDevice |  |
| `GET` | `/api/v1/allocate/devices/inventory` | AllocateListDeviceInventory |  |
| `POST` | `/api/v1/allocate/devices/inventory` | AllocateRegisterDeviceInventory |  |
| `GET` | `/api/v1/allocate/devices/investigation-summary` | AllocateGetDeviceInvestigationSummary |  |
| `POST` | `/api/v1/allocate/devices/parse-udi` | AllocateParseDeviceUdi |  |
| `GET` | `/api/v1/allocate/devices/quarantine` | AllocateListDeviceQuarantines |  |
| `POST` | `/api/v1/allocate/devices/quarantine` | AllocateInitiateDeviceQuarantine |  |
| `POST` | `/api/v1/allocate/devices/quarantine/release` | AllocateReleaseDeviceQuarantine |  |
| `GET` | `/api/v1/allocate/randomization/schemes` | AllocateListRandomizationSchemes |  |
| `POST` | `/api/v1/allocate/randomization/schemes` | AllocateDraftRandomizationScheme |  |
| `POST` | `/api/v1/allocate/randomization/schemes/{schemeId}/approve` | AllocateApproveRandomizationScheme |  |
| `POST` | `/api/v1/allocate/randomizations` | AllocateAssignParticipant |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/apheresis` | AllocateCgtApheresis |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/bedside-verify` | AllocateCgtBedsideVerify |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/certificates/{studyId}` | AllocateCgtListCertificates |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}` | AllocateCgtGetChainOfCustody |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/destruction-certificate` | AllocateCgtDestructionCertificate |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/infuse` | AllocateCgtInfuse |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/manufacturing-bind` | AllocateCgtManufacturingBind |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/milestone` | AllocateCgtMilestone |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/reconciliations/{studyId}` | AllocateCgtListReconciliations |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/returns` | AllocateCgtReturns |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/verify-barcode` | AllocateCgtVerifyBarcode |  |
| `GET` | `/api/v1/allocate/rtsm/kits/certificates/{certificateId}` | AllocateGetIpKitCertificate |  |
| `GET` | `/api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}` | AllocateGetIpKitSiteInventory |  |
| `POST` | `/api/v1/allocate/rtsm/kits/reconcile-batch` | AllocateReconcileIpKitBatch |  |
| `POST` | `/api/v1/allocate/rtsm/kits/seed-inventory` | AllocateSeedIpKitInventory |  |
| `POST` | `/api/v1/allocate/rtsm/kits/validate-scan` | AllocateValidateIpKitScan |  |
| `POST` | `/api/v1/allocate/schemes` | AllocateRegisterScheme |  |
| `POST` | `/api/v1/allocate/subjects/{subjectId}/randomize` | AllocateRandomizeSubject |  |
| `GET` | `/api/v1/allocate/supply` | AllocateListSupplyKits |  |
| `POST` | `/api/v1/allocate/supply/dispense` | AllocateDispenseSupplyKit |  |
| `POST` | `/api/v1/allocate/supply/receive` | AllocateReceiveSupplyKit |  |
| `POST` | `/api/v1/allocate/supply/{kitId}/reconcile` | AllocateReconcileSupplyKit |  |
| `POST` | `/api/v1/allocate/unblinding/emergency` | AllocateEmergencyUnblinding |  |
| `GET` | `/api/v1/allocate/unblinding/evidence/{unblindingEventId}` | AllocateGetRestrictedUnblindingEvidence |  |
