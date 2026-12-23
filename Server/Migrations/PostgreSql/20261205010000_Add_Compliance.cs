using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Conformidade dos computadores e chaves do BitLocker.</summary>
public partial class Add_Compliance : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeviceCompliance",
            columns: table => new
            {
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CollectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Overall = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Report = table.Column<string>(type: "text", nullable: false),
                Score = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceCompliance", x => x.DeviceID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceCompliance_OrganizationID",
            table: "DeviceCompliance",
            column: "OrganizationID");

        migrationBuilder.CreateTable(
            name: "BitLockerKeys",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CollectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Drive = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                KeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ProtectedPassword = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BitLockerKeys", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BitLockerKeys_DeviceID",
            table: "BitLockerKeys",
            column: "DeviceID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BitLockerKeys");

        migrationBuilder.DropTable(
            name: "DeviceCompliance");
    }
}
