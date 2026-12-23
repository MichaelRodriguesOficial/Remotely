using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Textos e cor do pedido de acesso (Personalização) e retirada do termo de uso.</summary>
public partial class Personalization_RemoveTerms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AccentColor",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 9,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ControlStatusText",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromptAllowText",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromptDenyText",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromptMessage",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 600,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromptTitle",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SupportContact",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ViewStatusText",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 120,
            nullable: true);

        migrationBuilder.DropTable(
            name: "TermsOfUse");

        migrationBuilder.DropTable(
            name: "DeviceTermsStates");

        migrationBuilder.DropTable(
            name: "TermsAcceptances");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // As tabelas do termo de uso não voltam (o recurso foi retirado).
        migrationBuilder.DropColumn(
            name: "AccentColor",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "ControlStatusText",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PromptAllowText",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PromptDenyText",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PromptMessage",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PromptTitle",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "SupportContact",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "ViewStatusText",
            table: "BrandingInfos");
    }
}
