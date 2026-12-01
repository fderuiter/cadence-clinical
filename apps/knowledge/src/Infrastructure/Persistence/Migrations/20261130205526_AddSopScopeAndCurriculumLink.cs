using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddSopScopeAndCurriculumLink : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CurriculumId",
            table: "knowledge_articles",
            type: "character varying(36)",
            maxLength: 36,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SiteCode",
            table: "knowledge_articles",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "StudyCode",
            table: "knowledge_articles",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "UpdatedAt",
            table: "knowledge_articles",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_knowledge_articles_CurriculumId",
            table: "knowledge_articles",
            column: "CurriculumId");

        migrationBuilder.CreateIndex(
            name: "IX_knowledge_articles_SiteCode",
            table: "knowledge_articles",
            column: "SiteCode");

        migrationBuilder.CreateIndex(
            name: "IX_knowledge_articles_StudyCode",
            table: "knowledge_articles",
            column: "StudyCode");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_knowledge_articles_CurriculumId",
            table: "knowledge_articles");

        migrationBuilder.DropIndex(
            name: "IX_knowledge_articles_SiteCode",
            table: "knowledge_articles");

        migrationBuilder.DropIndex(
            name: "IX_knowledge_articles_StudyCode",
            table: "knowledge_articles");

        migrationBuilder.DropColumn(
            name: "CurriculumId",
            table: "knowledge_articles");

        migrationBuilder.DropColumn(
            name: "SiteCode",
            table: "knowledge_articles");

        migrationBuilder.DropColumn(
            name: "StudyCode",
            table: "knowledge_articles");

        migrationBuilder.DropColumn(
            name: "UpdatedAt",
            table: "knowledge_articles");
    }
}
