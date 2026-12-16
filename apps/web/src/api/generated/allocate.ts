/**
 * Generated from docs/openapi/allocate_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/allocate/schemes": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateRegisterScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomizations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateAssignParticipant"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/allocations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListBlindedAllocations"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/unblinding/emergency": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateEmergencyUnblinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/unblinding/evidence/{unblindingEventId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetRestrictedUnblindingEvidence"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/receive": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReceiveSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/dispense": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateDispenseSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/{kitId}/reconcile": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReconcileSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListSupplyKits"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/subjects/{subjectId}/randomize": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateRandomizeSubject"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomization/schemes": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListRandomizationSchemes"];
    put?: never;
    post: operations["AllocateDraftRandomizationScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomization/schemes/{schemeId}/approve": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateApproveRandomizationScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/validate-scan": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateValidateIpKitScan"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/reconcile-batch": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReconcileIpKitBatch"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/seed-inventory": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateSeedIpKitInventory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/certificates/{certificateId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetIpKitCertificate"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetIpKitSiteInventory"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/apheresis": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtApheresis"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/milestone": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtMilestone"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/manufacturing-bind": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtManufacturingBind"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/bedside-verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtBedsideVerify"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/infuse": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtInfuse"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/returns": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtReturns"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/destruction-certificate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtDestructionCertificate"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/verify-barcode": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtVerifyBarcode"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtGetChainOfCustody"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/certificates/{studyId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtListCertificates"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/reconciliations/{studyId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtListReconciliations"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/parse-udi": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateParseDeviceUdi"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/inventory": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceInventory"];
    put?: never;
    post: operations["AllocateRegisterDeviceInventory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/dispense": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateDispenseDevice"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/deficiencies": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceDeficiencies"];
    put?: never;
    post: operations["AllocateLogDeviceDeficiency"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/deficiencies/{deficiency_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetDeviceDeficiency"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/quarantine": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceQuarantines"];
    put?: never;
    post: operations["AllocateInitiateDeviceQuarantine"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/quarantine/release": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReleaseDeviceQuarantine"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/investigation-summary": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetDeviceInvestigationSummary"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
}
export type webhooks = Record<string, never>;
export interface components {
  schemas: {
    Platform_ApproveSchemeHttpRequest: {
      reason_for_change?: null | string;
    };
    Platform_BlindedAllocationSummary: {
      /** Format: uuid */
      allocation_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      kit_reference: string;
      stratum_key: string;
      /** Format: int32 */
      sequence_number: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      allocated_at_utc: string;
    };
    Platform_CgtApheresisCreateRequest: {
      study_code: string;
      collection_site_code: string;
      subject_code: string;
      din?: null | string;
      /** Format: date-time */
      collection_timestamp?: null | string;
      apheresis_bag_identifier?: null | string;
      /** Format: double */
      volume_ml?: null | number | string;
      /** Format: double */
      cell_count_billions?: null | number | string;
      custodian_id?: null | string;
      custodian_name?: null | string;
      custodian_role?: null | string;
      notes?: null | string;
    };
    Platform_CgtBarcodeVerifyRequest: {
      barcode_payload: string;
      expected_subject_code?: null | string;
      expected_din?: null | string;
      expected_batch_id?: null | string;
    };
    Platform_CgtBedsideVerificationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      din: string;
      batch_id: null | string;
      bag_barcode_payload: string;
      patient_wristband_id: string;
      primary_verifier_id: string;
      primary_verifier_name?: null | string;
      primary_verifier_role?: null | string;
      /** @default  */
      primary_signature_token: string;
      /** @default  */
      secondary_verifier_id: string;
      secondary_verifier_name?: null | string;
      secondary_verifier_role?: null | string;
      /** @default  */
      secondary_signature_token: string;
      notes?: null | string;
    };
    Platform_CgtDestructionCertificateCreateRequest: {
      study_code: string;
      site_code: string;
      lot_number: string;
      kit_numbers: string[];
      vial_identifiers: string[];
      destruction_reason: string;
      destruction_method: string;
      destruction_facility: string;
      witness_1_id: string;
      witness_1_name?: null | string;
      witness_1_role?: null | string;
      /** @default  */
      witness_1_signature_token: string;
      /** @default  */
      witness_2_id: string;
      witness_2_name?: null | string;
      witness_2_role?: null | string;
      /** @default  */
      witness_2_signature_token: string;
      /**
       * Format: int32
       * @default 1
       */
      quantity_destroyed: number | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      subject_code?: null | string;
      din?: null | string;
      /** Format: uuid */
      coc_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtInfusionExecuteRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      unlock_token: string;
      primary_verifier_id: string;
      /** Format: date-time */
      infusion_start?: null | string;
      /** Format: date-time */
      infusion_end?: null | string;
      /** Format: double */
      volume_infused_ml?: null | number | string;
      /** @default false */
      adverse_event_observed: boolean;
      notes?: null | string;
    };
    Platform_CgtManufacturingBindRequest: {
      study_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      batch_id: string;
      manufacturing_facility_id: string;
      /** Format: date-time */
      synthesis_start?: null | string;
      /** Format: date-time */
      synthesis_end?: null | string;
      release_qc_status?: null | string;
      qualified_person_signoff_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtMilestoneCreateRequest: {
      study_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      stage: string;
      milestone_type: string;
      /** Format: date-time */
      timestamp?: null | string;
      location_name?: null | string;
      facility_id?: null | string;
      /** Format: double */
      latitude?: null | number | string;
      /** Format: double */
      longitude?: null | number | string;
      /** Format: double */
      temperature_celsius?: null | number | string;
      custodian_id?: null | string;
      custodian_name?: null | string;
      custodian_role?: null | string;
      carrier?: null | string;
      tracking_number?: null | string;
      /** @default true */
      seal_intact: boolean;
      seal_id?: null | string;
      dry_shipper_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtVialReturnReconciliationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      kit_number: string;
      vial_identifier: string;
      /**
       * Format: int32
       * @default 1
       */
      returned_quantity: number | string;
      /**
       * Format: int32
       * @default 0
       */
      intact_vials: number | string;
      /**
       * Format: int32
       * @default 1
       */
      used_vials: number | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      logged_by?: null | string;
      notes?: null | string;
    };
    Platform_ClinicalParticipantId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_ClinicalSiteId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_ClinicalStudyId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_ClinicalTenantId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_DeviceDeficiencyCreateRequest: {
      study_code: string;
      site_code: string;
      udi_di: string;
      lot_number: string;
      deficiency_description: string;
      /** Format: date-time */
      incident_date: string;
      /** Format: date-time */
      awareness_date: string;
      subject_code?: null | string;
      device_inventory_id?: null | string;
      serial_number?: null | string;
      /** @default Investigational Medical Device */
      device_name: string;
      /** @default MALFUNCTION */
      deficiency_type: string;
      /** @default false */
      could_lead_to_sade: boolean;
      /** @default false */
      patient_involved: boolean;
      /** @default NONE */
      health_impact: string;
      /** @default QUARANTINED_AT_SITE */
      action_taken_device: string;
      /** @default false */
      device_returned_to_sponsor: boolean;
      return_tracking_number?: null | string;
      /** @default DEVICE_SERIAL */
      quarantine_scope: string;
      /** @default Report investigational medical device deficiency / malfunction */
      reason_for_change: string;
      signature_token?: null | string;
    };
    Platform_DeviceDispensationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      device_inventory_id?: null | string;
      serial_number?: null | string;
      scanned_barcode?: null | string;
      /** @default Investigational device dispensation to participant */
      reason_for_change: string;
    };
    Platform_DeviceInventoryCreateRequest: {
      study_code: string;
      site_code: string;
      brand_name: string;
      udi_di: string;
      lot_number: string;
      serial_number?: null | string;
      device_identifier?: null | string;
      device_model?: null | string;
      /** @default THERAPEUTIC */
      device_type: string;
      /** @default CLASS_IIA */
      device_classification: string;
      raw_barcode?: null | string;
      /** Format: date-time */
      expiration_date?: null | string;
      /** Format: date-time */
      manufacturing_date?: null | string;
      software_version?: null | string;
      /**
       * Format: int32
       * @default 1
       */
      quantity: number | string;
      /** @default Investigational medical device inventory intake */
      reason_for_change: string;
    };
    Platform_DeviceQuarantineCreateRequest: {
      study_code: string;
      site_code: string;
      reason: string;
      /** @default DEVICE_SERIAL */
      scope: string;
      device_inventory_id?: null | string;
      lot_number?: null | string;
      serial_number?: null | string;
      /** @default Initiate medical device quarantine */
      reason_for_change: string;
    };
    Platform_DeviceQuarantineReleaseRequest: {
      quarantine_id: string;
      release_justification: string;
      signature_token: string;
      /** @default Authorized medical device quarantine release */
      reason_for_change: string;
    };
    Platform_EmergencyUnblindingReceipt: {
      /** Format: uuid */
      unblinding_event_id: string;
      /** Format: uuid */
      allocation_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      treatment_arm_code: string;
      treatment_arm_label: string;
      signature_receipt_id: string;
      signature_hash: string;
      audit_block_hash: string;
      /** Format: date-time */
      unblinded_at_utc: string;
    };
    Platform_EmergencyUnblindingRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      allocation_id: string;
      signer_display_name: string;
      clinical_justification: string;
      step_up_verification_token: string;
      reason_for_change: string;
    };
    Platform_IpKitBatchReconciliationRequest: {
      study_code: string;
      site_code: string;
      items: components["schemas"]["Platform_IpKitItemReconcileRequest"][];
      processed_by?: null | string;
      notes?: null | string;
      /** @default Batch IP kit reconciliation */
      reason_for_change: string;
    };
    Platform_IpKitCertificateResponse: {
      certificate_id: string;
      batch_id: string;
      batch_number: string;
      study_code: string;
      site_code: string;
      issued_by: string;
      /** Format: date-time */
      issued_at: string;
      kit_numbers: string[];
      digital_signature: string;
    };
    Platform_IpKitInventoryResponse: {
      kit_number: string;
      study_code: string;
      site_code: string;
      lot_number: string;
      /** Format: date-time */
      expiration_date: string;
      status: string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      /** Format: double */
      residual_volume_percentage?: null | number | string;
    };
    Platform_IpKitItemReconcileRequest: {
      kit_number: string;
      lot_number: string;
      expected_lot_number: string;
      /** Format: double */
      residual_volume_ml: null | number | string;
      /** Format: double */
      residual_volume_percentage: null | number | string;
      disposition: string;
      disposition_reason: string;
      notes?: null | string;
    };
    Platform_IpKitItemResponse: {
      kit_number: string;
      lot_number: string;
      expected_lot_number: string;
      /** Format: double */
      residual_volume_ml: null | number | string;
      /** Format: double */
      residual_volume_percentage: null | number | string;
      disposition: string;
      disposition_reason: string;
      is_quarantined: boolean;
    };
    Platform_IpKitReconciliationBatchResponse: {
      batch_id: string;
      batch_number: string;
      study_code: string;
      site_code: string;
      processed_by: string;
      /** Format: date-time */
      processed_at: string;
      /** Format: int32 */
      total_kits: number | string;
      /** Format: int32 */
      quarantined_kits: number | string;
      certificate_id: string;
      items: components["schemas"]["Platform_IpKitItemResponse"][];
      certificate: components["schemas"]["Platform_IpKitCertificateResponse"];
    };
    Platform_IpKitScanValidateRequest: {
      kit_number: string;
      study_code: string;
      site_code: string;
      scanned_lot_number?: null | string;
    };
    Platform_IpKitScanValidateResponse: {
      kit_number: string;
      expected_lot_number: string;
      scanned_lot_number: null | string;
      is_lot_match: boolean;
      is_valid: boolean;
      status: string;
      message: string;
    };
    Platform_IpKitSeedItem: {
      kit_number: string;
      lot_number: string;
      /** Format: date-time */
      expiration_date: string;
      status?: null | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      /** Format: double */
      residual_volume_percentage?: null | number | string;
      treatment_arm?: null | string;
    };
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Platform_RandomizationAssignmentRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      scheme_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      stratum_key: string;
      kit_reference: string;
      reason_for_change: string;
    };
    Platform_RandomizationReceipt: {
      /** Format: uuid */
      allocation_id: string;
      kit_reference: string;
      stratum_key: string;
      /** Format: int32 */
      sequence_number: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      allocated_at_utc: string;
    };
    Platform_RandomizationResponse: {
      /** Format: uuid */
      randomization_id: string;
      subject_code: string;
      study_code: string;
      /** Format: int32 */
      scheme_version: number | string;
      stratum_key: string;
      kit_number: null | string;
      status: string;
      /** Format: date-time */
      randomized_at: string;
    };
    Platform_RandomizationSchemeDraftRequest: {
      study_code: string;
      method: string;
      arms: {
        [key: string]: number | string;
      };
      stratification_factors?: null | {
        [key: string]: string[];
      };
      block_sizes?: null | (number | string)[];
      /** Format: int32 */
      slots_per_stratum?: null | number | string;
      /** Format: double */
      preferred_arm_probability?: null | number | string;
      /** @default false */
      requires_kit: boolean;
      reason_for_change?: null | string;
    };
    Platform_RandomizationSchemeRegistration: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      scheme_code: string;
      /** Format: int32 */
      block_size: number | string;
      arms: components["schemas"]["Platform_TreatmentArmDefinition"][];
      reason_for_change: string;
    };
    Platform_RandomizationSchemeResponse: {
      /** Format: uuid */
      id: string;
      study_code: string;
      /** Format: int32 */
      version: number | string;
      method: string;
      status: string;
      arms: {
        [key: string]: number | string;
      };
      stratification_factors: {
        [key: string]: string[];
      };
      block_sizes: (number | string)[];
      /** Format: int32 */
      slots_per_stratum: number | string;
      /** Format: double */
      preferred_arm_probability: number | string;
      requires_kit: boolean;
      /** Format: int32 */
      list_size: number | string;
      configuration_hash: string;
      drafted_by: string;
      /** Format: date-time */
      drafted_at: string;
      approved_by: null | string;
      /** Format: date-time */
      approved_at: null | string;
      /** Format: date-time */
      retired_at: null | string;
      /**
       * Format: int32
       * @default 0
       */
      arm_count: number | string;
    };
    Platform_RandomizationSchemeSummary: {
      /** Format: uuid */
      scheme_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      scheme_code: string;
      /** Format: int32 */
      block_size: number | string;
      /** Format: int32 */
      arm_count: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      registered_at_utc: string;
    };
    Platform_RandomizeSubjectRequest: {
      stratification_factors?: null | {
        [key: string]: string;
      };
      site_code?: null | string;
      reason_for_change?: null | string;
      study_code?: null | string;
    };
    Platform_ReconcileKitRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      reason_for_change: string;
    };
    Platform_RestrictedUnblindingEvidenceSummary: {
      /** Format: uuid */
      unblinding_event_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      allocation_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      signer_display_name: string;
      clinical_justification: string;
      signature_receipt_id: string;
      signature_hash: string;
      audit_block_hash: string;
      /** Format: date-time */
      unblinded_at_utc: string;
    };
    Platform_SeedInventoryRequest: {
      study_code: string;
      site_code: string;
      kits: components["schemas"]["Platform_IpKitSeedItem"][];
    };
    Platform_SupplyKitCustodySummary: {
      /** Format: uuid */
      kit_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      kit_reference: string;
      lot_number: string;
      status: string;
      dispensed_to_participant_key:
        null | components["schemas"]["Platform_ClinicalParticipantId"];
      /** Format: date-time */
      expires_at_utc: string;
      audit_block_hash: string;
      /** Format: date-time */
      updated_at_utc: string;
    };
    Platform_SupplyKitDispenseRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      kit_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      reason_for_change: string;
    };
    Platform_SupplyKitReceiptRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      kit_reference: string;
      lot_number: string;
      /** Format: date-time */
      expires_at_utc: string;
      reason_for_change: string;
    };
    Platform_TreatmentArmDefinition: {
      arm_code: string;
      arm_label: string;
      /** Format: int32 */
      allocation_ratio: number | string;
    };
    Platform_UdiParseRequest: {
      raw_barcode: string;
    };
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  AllocateRegisterScheme: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationSchemeRegistration"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeSummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateAssignParticipant: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationAssignmentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationReceipt"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateListBlindedAllocations: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlindedAllocationSummary"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateEmergencyUnblinding: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_EmergencyUnblindingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_EmergencyUnblindingReceipt"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateGetRestrictedUnblindingEvidence: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path: {
        unblindingEventId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RestrictedUnblindingEvidenceSummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateReceiveSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SupplyKitReceiptRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateDispenseSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SupplyKitDispenseRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateReconcileSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        kitId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ReconcileKitRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateListSupplyKits: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateRandomizeSubject: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
      };
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizeSubjectRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateListRandomizationSchemes: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateDraftRandomizationScheme: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationSchemeDraftRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateApproveRandomizationScheme: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        schemeId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Platform_ApproveSchemeHttpRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateValidateIpKitScan: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_IpKitScanValidateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitScanValidateResponse"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateReconcileIpKitBatch: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_IpKitBatchReconciliationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitReconciliationBatchResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateSeedIpKitInventory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SeedInventoryRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitInventoryResponse"][];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateGetIpKitCertificate: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        certificateId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitCertificateResponse"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateGetIpKitSiteInventory: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
        siteId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitInventoryResponse"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateCgtApheresis: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtApheresisCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtMilestone: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtMilestoneCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtManufacturingBind: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtManufacturingBindRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtBedsideVerify: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtBedsideVerificationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtInfuse: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtInfusionExecuteRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtReturns: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtVialReturnReconciliationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtDestructionCertificate: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtDestructionCertificateCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtVerifyBarcode: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtBarcodeVerifyRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtGetChainOfCustody: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtListCertificates: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateCgtListReconciliations: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateParseDeviceUdi: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_UdiParseRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateListDeviceInventory: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
        udi_di?: string;
        lot_number?: string;
        serial_number?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateRegisterDeviceInventory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceInventoryCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateDispenseDevice: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceDispensationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateListDeviceDeficiencies: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateLogDeviceDeficiency: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceDeficiencyCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateGetDeviceDeficiency: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        deficiency_id: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateListDeviceQuarantines: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateInitiateDeviceQuarantine: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceQuarantineCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  AllocateReleaseDeviceQuarantine: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceQuarantineReleaseRequest"];
      };
    };
    responses: {
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AllocateGetDeviceInvestigationSummary: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
}
