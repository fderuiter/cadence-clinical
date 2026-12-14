using System;

using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddDurableAuthorityControlPlane : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "authority_revocations",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                session_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                revoked_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                audit_entry_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_authority_revocations", x => x.id);
                table.ForeignKey(
                    name: "FK_authority_revocations_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "privileged_session_activities",
            schema: "kernel",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                session_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cleared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_privileged_session_activities", x => new { x.tenant_id, x.session_key });
                table.ForeignKey(
                    name: "FK_privileged_session_activities_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "refresh_token_families",
            schema: "kernel",
            columns: table => new
            {
                family_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                client_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                session_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                is_privileged = table.Column<bool>(type: "boolean", nullable: false),
                has_mfa = table.Column<bool>(type: "boolean", nullable: false),
                authenticated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                current_generation = table.Column<int>(type: "integer", nullable: false),
                is_revoked = table.Column<bool>(type: "boolean", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocation_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_refresh_token_families", x => x.family_id);
                table.ForeignKey(
                    name: "FK_refresh_token_families_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "refresh_token_generations",
            schema: "kernel",
            columns: table => new
            {
                token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                family_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                generation = table.Column<int>(type: "integer", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                is_consumed = table.Column<bool>(type: "boolean", nullable: false),
                consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_refresh_token_generations", x => x.token_hash);
                table.ForeignKey(
                    name: "FK_refresh_token_generations_refresh_token_families_family_id",
                    column: x => x.family_id,
                    principalSchema: "kernel",
                    principalTable: "refresh_token_families",
                    principalColumn: "family_id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_refresh_token_generations_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_authority_revocations_tenant_id_actor_id_revoked_at",
            schema: "kernel",
            table: "authority_revocations",
            columns: new[] { "tenant_id", "actor_id", "revoked_at" });

        migrationBuilder.CreateIndex(
            name: "IX_authority_revocations_tenant_id_session_id",
            schema: "kernel",
            table: "authority_revocations",
            columns: new[] { "tenant_id", "session_id" });

        migrationBuilder.CreateIndex(
            name: "IX_privileged_session_activities_tenant_id_actor_id",
            schema: "kernel",
            table: "privileged_session_activities",
            columns: new[] { "tenant_id", "actor_id" });

        migrationBuilder.CreateIndex(
            name: "IX_refresh_token_families_tenant_id_actor_id",
            schema: "kernel",
            table: "refresh_token_families",
            columns: new[] { "tenant_id", "actor_id" });

        migrationBuilder.CreateIndex(
            name: "IX_refresh_token_families_tenant_id_session_id",
            schema: "kernel",
            table: "refresh_token_families",
            columns: new[] { "tenant_id", "session_id" });

        migrationBuilder.CreateIndex(
            name: "IX_refresh_token_generations_family_id",
            schema: "kernel",
            table: "refresh_token_generations",
            column: "family_id");

        migrationBuilder.CreateIndex(
            name: "IX_refresh_token_generations_tenant_id_family_id_generation",
            schema: "kernel",
            table: "refresh_token_generations",
            columns: new[] { "tenant_id", "family_id", "generation" });

        migrationBuilder.EnableTenantIsolation(
            "kernel",
            "privileged_session_activities",
            "authority_revocations",
            "refresh_token_families",
            "refresh_token_generations");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableTenantIsolation(
            "kernel",
            "privileged_session_activities",
            "authority_revocations",
            "refresh_token_families",
            "refresh_token_generations");

        migrationBuilder.DropTable(
            name: "authority_revocations",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "privileged_session_activities",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "refresh_token_generations",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "refresh_token_families",
            schema: "kernel");
    }
}
