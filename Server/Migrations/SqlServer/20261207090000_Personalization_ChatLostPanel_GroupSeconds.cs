using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.SqlServer;

/// <summary>Personalização: boas-vindas do chat, padrão do modo perdido e tela de entrada do painel; tempo do aceite por grupo.</summary>
public partial class Personalization_ChatLostPanel_GroupSeconds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ChatWelcomeMessage",
            table: "BrandingInfos",
            type: "nvarchar(600)",
            maxLength: 600,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LostModeMessage",
            table: "BrandingInfos",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LostModePhone",
            table: "BrandingInfos",
            type: "nvarchar(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PanelName",
            table: "BrandingInfos",
            type: "nvarchar(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "PanelShowLogo",
            table: "BrandingInfos",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "PanelTagline",
            table: "BrandingInfos",
            type: "nvarchar(160)",
            maxLength: 160,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RemoteControlConsentSeconds",
            table: "DeviceGroups",
            type: "int",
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
