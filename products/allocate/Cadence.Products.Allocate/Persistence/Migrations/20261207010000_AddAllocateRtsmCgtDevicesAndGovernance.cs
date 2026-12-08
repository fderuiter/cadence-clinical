using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Adds versioned randomization schemes/slots/allocations, RTSM IP kit reconciliation, CGT chain-of-custody,
/// medical device UDI/deficiency/quarantine tables, durable signature tokens, blinding isolation policies, and RLS.
/// </summary>
public sealed partial class AddAllocateRtsmCgtDevicesAndGovernance : Migration
{
    private const string Schema = AllocateDbContext.AllocateSchemaName;

    private static readonly string[] NewTenantTables =
    [
        "randomization_schemes",
        "randomization_list_slots",
        "randomization_allocations",
        "ip_kit_inventory_items",
        "ip_kit_reconciliation_batches",
        "ip_kit_reconciliation_certificates",
        "cgt_chains_of_custody",
        "cgt_milestone_events",
        "cgt_bedside_verifications",
        "cgt_vial_return_reconciliations",
        "cgt_destruction_certificates",
        "device_inventory_items",
        "device_deficiencies",
        "device_quarantine_records"
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "OldValuesJson", schema: Schema, table: "audit_log_entries");
        migrationBuilder.DropColumn(name: "NewValuesJson", schema: Schema, table: "audit_log_entries");
        migrationBuilder.AddColumn<string>(name: "ChangesJson", schema: Schema, table: "audit_log_entries", type: "text", nullable: true);
        migrationBuilder.AddColumn<long>(name: "VersionIndex", schema: Schema, table: "audit_log_entries", type: "bigint", nullable: false, defaultValue: 1L);
        migrationBuilder.CreateIndex(name: "IX_audit_log_entries_tenant_id", schema: Schema, table: "audit_log_entries", column: "tenant_id");

        migrationBuilder.CreateGxPProductSignatureTokens(Schema);

        CreateRandomizationAndIpKitTables(migrationBuilder);
        CreateCgtTables(migrationBuilder);
        CreateDeviceTables(migrationBuilder);

        foreach (string table in NewTenantTables)
        {
            migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, table));
        }

        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_list_slots"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_allocations"));
        migrationBuilder.Sql(AllocateRtsmTriggerSql.EnableTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateRtsmTriggerSql.DisableTriggersSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("randomization_allocations"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("randomization_list_slots"));

        for (int i = NewTenantTables.Length - 1; i >= 0; i--)
        {
            string table = NewTenantTables[i];
            migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn(Schema, table));
            migrationBuilder.DropTable(name: table, schema: Schema);
        }

        migrationBuilder.DropTable(name: "consumed_signature_tokens", schema: Schema);
        migrationBuilder.DropIndex(name: "IX_audit_log_entries_tenant_id", schema: Schema, table: "audit_log_entries");
        migrationBuilder.DropColumn(name: "ChangesJson", schema: Schema, table: "audit_log_entries");
        migrationBuilder.DropColumn(name: "VersionIndex", schema: Schema, table: "audit_log_entries");
        migrationBuilder.AddColumn<string>(name: "OldValuesJson", schema: Schema, table: "audit_log_entries", type: "text", nullable: true);
        migrationBuilder.AddColumn<string>(name: "NewValuesJson", schema: Schema, table: "audit_log_entries", type: "text", nullable: true);
    }

    private static void CreateRandomizationAndIpKitTables(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "randomization_schemes",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ArmsJson = table.Column<string>(type: "jsonb", nullable: false),
                StratificationFactorsJson = table.Column<string>(type: "jsonb", nullable: false),
                BlockSizesJson = table.Column<string>(type: "jsonb", nullable: false),
                SlotsPerStratum = table.Column<int>(type: "integer", nullable: false),
                PreferredArmProbability = table.Column<double>(type: "double precision", nullable: false),
                RequiresKit = table.Column<bool>(type: "boolean", nullable: false),
                ConfigurationHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DraftedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DraftedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ApprovedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ApprovalReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                RetiredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_randomization_schemes", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_randomization_schemes_tenant_id_StudyCode_Version",
            schema: Schema,
            table: "randomization_schemes",
            columns: ["tenant_id", "StudyCode", "Version"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_randomization_schemes_TenantId_StudyCode_Approved",
            schema: Schema,
            table: "randomization_schemes",
            columns: ["tenant_id", "StudyCode"],
            unique: true,
            filter: "\"Status\" = 'Approved'");

        migrationBuilder.CreateTable(
            name: "randomization_list_slots",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SchemeId = table.Column<Guid>(type: "uuid", nullable: false),
                StratumKey = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                ArmCiphertext = table.Column<string>(type: "text", nullable: false),
                AllocationId = table.Column<Guid>(type: "uuid", nullable: true),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_randomization_list_slots", x => x.Id);
                table.ForeignKey(
                    name: "FK_randomization_list_slots_randomization_schemes_SchemeId",
                    column: x => x.SchemeId,
                    principalSchema: Schema,
                    principalTable: "randomization_schemes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_randomization_list_slots_AllocationId",
            schema: Schema,
            table: "randomization_list_slots",
            column: "AllocationId",
            unique: true,
            filter: "\"AllocationId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_randomization_list_slots_SchemeId_StratumKey_Sequence",
            schema: Schema,
            table: "randomization_list_slots",
            columns: ["SchemeId", "StratumKey", "Sequence"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "randomization_allocations",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SchemeId = table.Column<Guid>(type: "uuid", nullable: false),
                SchemeVersion = table.Column<int>(type: "integer", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StratumKey = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                StratificationFactorsJson = table.Column<string>(type: "jsonb", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                ArmCiphertext = table.Column<string>(type: "text", nullable: false),
                KitNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AllocatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AllocatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_randomization_allocations", x => x.Id);
                table.ForeignKey(
                    name: "FK_randomization_allocations_randomization_schemes_SchemeId",
                    column: x => x.SchemeId,
                    principalSchema: Schema,
                    principalTable: "randomization_schemes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_randomization_allocations_SchemeId_StratumKey_Sequence",
            schema: Schema,
            table: "randomization_allocations",
            columns: ["SchemeId", "StratumKey", "Sequence"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_randomization_allocations_tenant_id_StudyCode_AllocatedAt",
            schema: Schema,
            table: "randomization_allocations",
            columns: ["tenant_id", "StudyCode", "AllocatedAt"]);

        migrationBuilder.CreateIndex(
            name: "IX_randomization_allocations_tenant_id_StudyCode_SubjectCode",
            schema: Schema,
            table: "randomization_allocations",
            columns: ["tenant_id", "StudyCode", "SubjectCode"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "ip_kit_inventory_items",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                KitNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                LotNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ExpirationDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                TreatmentArm = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AssignedSubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                AssignedRandomizationId = table.Column<Guid>(type: "uuid", nullable: true),
                DispensedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ResidualVolumeMl = table.Column<double>(type: "double precision", nullable: true),
                ResidualVolumePercentage = table.Column<double>(type: "double precision", nullable: true),
                DispositionReason = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                LastReconciledBatchId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                LastReconciledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastReconciledBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_ip_kit_inventory_items", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ip_kit_inventory_items_AssignedRandomizationId",
            schema: Schema,
            table: "ip_kit_inventory_items",
            column: "AssignedRandomizationId",
            unique: true,
            filter: "\"AssignedRandomizationId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ip_kit_inventory_items_tenant_id_StudyCode_SiteCode_KitNumber",
            schema: Schema,
            table: "ip_kit_inventory_items",
            columns: ["tenant_id", "StudyCode", "SiteCode", "KitNumber"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "ip_kit_reconciliation_batches",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ProcessedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TotalKits = table.Column<int>(type: "integer", nullable: false),
                QuarantinedKits = table.Column<int>(type: "integer", nullable: false),
                CertificateId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ItemsJson = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_ip_kit_reconciliation_batches", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ip_kit_reconciliation_batches_tenant_id_BatchNumber",
            schema: Schema,
            table: "ip_kit_reconciliation_batches",
            columns: ["tenant_id", "BatchNumber"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "ip_kit_reconciliation_certificates",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                CertificateId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                BatchId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                IssuedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                KitNumbersJson = table.Column<string>(type: "text", nullable: false),
                SummaryJson = table.Column<string>(type: "text", nullable: false),
                DigitalSignature = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_ip_kit_reconciliation_certificates", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ip_kit_reconciliation_certificates_tenant_id_CertificateId",
            schema: Schema,
            table: "ip_kit_reconciliation_certificates",
            columns: ["tenant_id", "CertificateId"],
            unique: true);
    }

    private static void CreateCgtTables(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "cgt_chains_of_custody",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Din = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                BatchId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CollectionSiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ManufacturingFacilityId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CurrentStage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CryoTempExcursionCount = table.Column<int>(type: "integer", nullable: false),
                LowestTempCelsius = table.Column<double>(type: "double precision", nullable: true),
                UnlockToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                HarvestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                InfusedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReconciledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_cgt_chains_of_custody", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_cgt_chains_of_custody_Din", schema: Schema, table: "cgt_chains_of_custody", column: "Din");
        migrationBuilder.CreateIndex(
            name: "IX_cgt_chains_of_custody_tenant_id_StudyCode_SubjectCode",
            schema: Schema,
            table: "cgt_chains_of_custody",
            columns: ["tenant_id", "StudyCode", "SubjectCode"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "cgt_milestone_events",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ChainOfCustodyId = table.Column<Guid>(type: "uuid", nullable: false),
                Stage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                MilestoneType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LocationName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                FacilityId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Latitude = table.Column<double>(type: "double precision", nullable: true),
                Longitude = table.Column<double>(type: "double precision", nullable: true),
                TemperatureCelsius = table.Column<double>(type: "double precision", nullable: true),
                TemperatureStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CustodianId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CustodianName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CustodianRole = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Carrier = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                TrackingNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                SealIntact = table.Column<bool>(type: "boolean", nullable: false),
                SealId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                DryShipperId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cgt_milestone_events", x => x.Id);
                table.ForeignKey(
                    name: "FK_cgt_milestone_events_cgt_chains_of_custody_ChainOfCustodyId",
                    column: x => x.ChainOfCustodyId,
                    principalSchema: Schema,
                    principalTable: "cgt_chains_of_custody",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_cgt_milestone_events_ChainOfCustodyId", schema: Schema, table: "cgt_milestone_events", column: "ChainOfCustodyId");
        migrationBuilder.CreateIndex(name: "IX_cgt_milestone_events_tenant_id_StudyCode", schema: Schema, table: "cgt_milestone_events", columns: ["tenant_id", "StudyCode"]);

        migrationBuilder.CreateTable(
            name: "cgt_bedside_verifications",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Din = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                BatchId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PatientWristbandId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                PrimaryVerifierId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                PrimaryVerifierName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PrimaryVerifierRole = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                PrimarySignatureToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                SecondaryVerifierId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SecondaryVerifierName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                SecondaryVerifierRole = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                SecondarySignatureToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                UnlockToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                IsMatch = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_cgt_bedside_verifications", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_cgt_bedside_verifications_tenant_id_StudyCode_SubjectCode", schema: Schema, table: "cgt_bedside_verifications", columns: ["tenant_id", "StudyCode", "SubjectCode"]);
        migrationBuilder.CreateIndex(name: "IX_cgt_bedside_verifications_UnlockToken", schema: Schema, table: "cgt_bedside_verifications", column: "UnlockToken");

        migrationBuilder.CreateTable(
            name: "cgt_vial_return_reconciliations",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                KitNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                VialIdentifier = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReturnedQuantity = table.Column<int>(type: "integer", nullable: false),
                IntactVials = table.Column<int>(type: "integer", nullable: false),
                UsedVials = table.Column<int>(type: "integer", nullable: false),
                ResidualVolumeMl = table.Column<double>(type: "double precision", nullable: true),
                AdherencePercentage = table.Column<double>(type: "double precision", nullable: false),
                Disposition = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LoggedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                LoggedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CertificateId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_cgt_vial_return_reconciliations", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_cgt_vial_return_reconciliations_tenant_id_StudyCode", schema: Schema, table: "cgt_vial_return_reconciliations", columns: ["tenant_id", "StudyCode"]);
        migrationBuilder.CreateIndex(name: "IX_cgt_vial_return_reconciliations_VialIdentifier", schema: Schema, table: "cgt_vial_return_reconciliations", column: "VialIdentifier");

        migrationBuilder.CreateTable(
            name: "cgt_destruction_certificates",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                CertificateNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ChainOfCustodyId = table.Column<Guid>(type: "uuid", nullable: true),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Din = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                LotNumber = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                KitNumbersJson = table.Column<string>(type: "text", nullable: false),
                VialIdentifiersJson = table.Column<string>(type: "text", nullable: false),
                QuantityDestroyed = table.Column<int>(type: "integer", nullable: false),
                UnitOfMeasure = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ResidualVolumeMl = table.Column<double>(type: "double precision", nullable: true),
                DestructionReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                DestructionMethod = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DestructionFacility = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DestructionTimestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Witness1Id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Witness1Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Witness1Role = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Witness1SignatureToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                Witness2Id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Witness2Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Witness2Role = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Witness2SignatureToken = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                CryptographicSeal = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cgt_destruction_certificates", x => x.Id);
                table.ForeignKey(
                    name: "FK_cgt_destruction_certificates_cgt_chains_of_custody_ChainOfC~",
                    column: x => x.ChainOfCustodyId,
                    principalSchema: Schema,
                    principalTable: "cgt_chains_of_custody",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_cgt_destruction_certificates_ChainOfCustodyId", schema: Schema, table: "cgt_destruction_certificates", column: "ChainOfCustodyId");
        migrationBuilder.CreateIndex(name: "IX_cgt_destruction_certificates_tenant_id_CertificateNumber", schema: Schema, table: "cgt_destruction_certificates", columns: ["tenant_id", "CertificateNumber"], unique: true);
        migrationBuilder.CreateIndex(name: "IX_cgt_destruction_certificates_tenant_id_StudyCode", schema: Schema, table: "cgt_destruction_certificates", columns: ["tenant_id", "StudyCode"]);
    }

    private static void CreateDeviceTables(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "device_inventory_items",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DeviceIdentifier = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                BrandName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                DeviceModel = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DeviceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceClassification = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UdiDi = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                UdiPi = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                UdiCarrierFormat = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LotNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SerialNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ExpirationDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ManufacturingDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SoftwareVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsDispensationBlocked = table.Column<bool>(type: "boolean", nullable: false),
                AllocatedSubjectCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DispensedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DispensedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                QuarantinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                QuarantinedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                QuarantineReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_device_inventory_items", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_device_inventory_items_SerialNumber", schema: Schema, table: "device_inventory_items", column: "SerialNumber");
        migrationBuilder.CreateIndex(name: "IX_device_inventory_items_tenant_id_StudyCode_SiteCode", schema: Schema, table: "device_inventory_items", columns: ["tenant_id", "StudyCode", "SiteCode"]);
        migrationBuilder.CreateIndex(name: "IX_device_inventory_items_tenant_id_StudyCode_Status", schema: Schema, table: "device_inventory_items", columns: ["tenant_id", "StudyCode", "Status"]);
        migrationBuilder.CreateIndex(name: "IX_device_inventory_items_UdiDi_LotNumber", schema: Schema, table: "device_inventory_items", columns: ["UdiDi", "LotNumber"]);

        migrationBuilder.CreateTable(
            name: "device_deficiencies",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DeviceInventoryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                UdiDi = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                LotNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SerialNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DeviceName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                DeficiencyType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeficiencyDescription = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                IncidentDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AwarenessDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CouldLeadToSade = table.Column<bool>(type: "boolean", nullable: false),
                PatientInvolved = table.Column<bool>(type: "boolean", nullable: false),
                HealthImpact = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ActionTakenDevice = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceReturnedToSponsor = table.Column<bool>(type: "boolean", nullable: false),
                ReturnTrackingNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                RootCauseAnalysis = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                SponsorEvaluation = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                QuarantineTriggered = table.Column<bool>(type: "boolean", nullable: false),
                QuarantineScope = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SafetyCaseCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                SafetyClassification = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                InvestigationStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_device_deficiencies", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_device_deficiencies_SafetyCaseCode", schema: Schema, table: "device_deficiencies", column: "SafetyCaseCode");
        migrationBuilder.CreateIndex(name: "IX_device_deficiencies_tenant_id_StudyCode_SiteCode", schema: Schema, table: "device_deficiencies", columns: ["tenant_id", "StudyCode", "SiteCode"]);

        migrationBuilder.CreateTable(
            name: "device_quarantine_records",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DeficiencyId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DeviceInventoryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Scope = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LotNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                SerialNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Reason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                QuarantinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                QuarantinedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReleasedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ReleaseJustification = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_device_quarantine_records", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_device_quarantine_records_DeviceInventoryId", schema: Schema, table: "device_quarantine_records", column: "DeviceInventoryId");
        migrationBuilder.CreateIndex(name: "IX_device_quarantine_records_tenant_id_StudyCode_Status", schema: Schema, table: "device_quarantine_records", columns: ["tenant_id", "StudyCode", "Status"]);
    }
}
