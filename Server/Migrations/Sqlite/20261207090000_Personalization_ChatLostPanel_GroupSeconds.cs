using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Personalização: boas-vindas do chat, padrão do modo perdido e tela de entrada do painel; tempo do aceite por grupo.</summary>
public partial class Personalization_ChatLostPanel_GroupSeconds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ChatWelcomeMessage",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 600,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LostModeMessage",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LostModePhone",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PanelName",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "PanelShowLogo",
            table: "BrandingInfos",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "PanelTagline",
            table: "BrandingInfos",
            type: "TEXT",
            maxLength: 160,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RemoteControlConsentSeconds",
            table: "DeviceGroups",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ChatWelcomeMessage",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "LostModeMessage",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "LostModePhone",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PanelName",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PanelShowLogo",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "PanelTagline",
            table: "BrandingInfos");

        migrationBuilder.DropColumn(
            name: "RemoteControlConsentSeconds",
            table: "DeviceGroups");
    }
}
