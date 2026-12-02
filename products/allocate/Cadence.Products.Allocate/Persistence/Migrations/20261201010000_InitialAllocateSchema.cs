using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialAllocateSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "allocate");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                OldValuesJson = table.Column<string>(type: "text", nullable: true),
                NewValuesJson = table.Column<string>(type: "text", nullable: true),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_log_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "allocate_randomization_schemes",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                SchemeCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                BlockSize = table.Column<int>(type: "integer", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                RegisteredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_randomization_schemes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "allocate_treatment_arms",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                scheme_id = table.Column<Guid>(type: "uuid", nullable: false),
                ArmCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ArmLabel = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                AllocationRatio = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_treatment_arms", x => x.Id);
                table.ForeignKey(
                    name: "FK_allocate_treatment_arms_allocate_randomization_schemes_scheme_id",
                    column: x => x.scheme_id,
                    principalSchema: "allocate",
                    principalTable: "allocate_randomization_schemes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "allocate_randomization_allocations",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                scheme_id = table.Column<Guid>(type: "uuid", nullable: false),
                treatment_arm_id = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                StratumKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                KitReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SequenceNumber = table.Column<int>(type: "integer", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AllocatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_randomization_allocations", x => x.Id);
                table.ForeignKey(
                    name: "FK_allocate_randomization_allocations_allocate_randomization_schemes_scheme_id",
                    column: x => x.scheme_id,
                    principalSchema: "allocate",
                    principalTable: "allocate_randomization_schemes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_allocate_randomization_allocations_allocate_treatment_arms_treatment_arm_id",
                    column: x => x.treatment_arm_id,
                    principalSchema: "allocate",
                    principalTable: "allocate_treatment_arms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "allocate_unblinding_events",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                allocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                SignerDisplayName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ClinicalJustification = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignatureHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                UnblindedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_unblinding_events", x => x.Id);
                table.ForeignKey(
                    name: "FK_allocate_unblinding_events_allocate_randomization_allocations_allocation_id",
                    column: x => x.allocation_id,
                    principalSchema: "allocate",
                    principalTable: "allocate_randomization_allocations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "allocate_supply_kits",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                KitReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                LotNumber = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                dispensed_to_participant_key = table.Column<Guid>(type: "uuid", nullable: true),
                ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_supply_kits", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_allocate_randomization_schemes_tenant_id_study_key_SchemeCode",
            schema: "allocate",
            table: "allocate_randomization_schemes",
            columns: new[] { "tenant_id", "study_key", "SchemeCode" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_treatment_arms_tenant_id_scheme_id_ArmCode",
            schema: "allocate",
            table: "allocate_treatment_arms",
            columns: new[] { "tenant_id", "scheme_id", "ArmCode" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_randomization_allocations_tenant_id_study_key_participant_key",
            schema: "allocate",
            table: "allocate_randomization_allocations",
            columns: new[] { "tenant_id", "study_key", "participant_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_events_tenant_id_allocation_id_UnblindedAtUtc",
            schema: "allocate",
            table: "allocate_unblinding_events",
            columns: new[] { "tenant_id", "allocation_id", "UnblindedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_allocate_supply_kits_tenant_id_study_key_KitReference",
            schema: "allocate",
            table: "allocate_supply_kits",
            columns: new[] { "tenant_id", "study_key", "KitReference" },
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_randomization_schemes"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_treatment_arms"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_randomization_allocations"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_unblinding_events"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_supply_kits"));

        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_treatment_arms"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_randomization_allocations"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_events"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableImmutabilityTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableImmutabilityTriggersSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_unblinding_events"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_randomization_allocations"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_treatment_arms"));

        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_supply_kits"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_unblinding_events"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_randomization_allocations"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_treatment_arms"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_randomization_schemes"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "audit_log_entries"));

        migrationBuilder.DropTable(name: "allocate_supply_kits", schema: "allocate");
        migrationBuilder.DropTable(name: "allocate_unblinding_events", schema: "allocate");
        migrationBuilder.DropTable(name: "allocate_randomization_allocations", schema: "allocate");
        migrationBuilder.DropTable(name: "allocate_treatment_arms", schema: "allocate");
        migrationBuilder.DropTable(name: "allocate_randomization_schemes", schema: "allocate");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "allocate");
    }
}
