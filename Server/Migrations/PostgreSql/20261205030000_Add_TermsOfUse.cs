using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Termo de uso na tela de entrada e aceites.</summary>
public partial class Add_TermsOfUse : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TermsOfUse",
            columns: table => new
            {
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TermsOfUse", x => x.OrganizationID);
            });

        migrationBuilder.CreateTable(
            name: "DeviceTermsStates",
            columns: table => new
            {
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Success = table.Column<bool>(type: "boolean", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceTermsStates", x => x.DeviceID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceTermsStates_OrganizationID",
            table: "DeviceTermsStates",
            column: "OrganizationID");

        migrationBuilder.CreateTable(
            name: "TermsAcceptances",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TermsAcceptances", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TermsAcceptances_DeviceID",
            table: "TermsAcceptances",
            column: "DeviceID");

        migrationBuilder.CreateIndex(
            name: "IX_TermsAcceptances_OrganizationID",
            table: "TermsAcceptances",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TermsAcceptances");

        migrationBuilder.DropTable(
            name: "DeviceTermsStates");

        migrationBuilder.DropTable(
            name: "TermsOfUse");
    }
}
