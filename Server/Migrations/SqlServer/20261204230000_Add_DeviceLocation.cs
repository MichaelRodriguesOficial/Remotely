using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.SqlServer;

/// <summary>Localização dos computadores e modo perdido.</summary>
public partial class Add_DeviceLocation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeviceLocations",
            columns: table => new
            {
                ID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                AccuracyMeters = table.Column<double>(type: "float", nullable: true),
                Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CapturedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DeviceID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                Latitude = table.Column<double>(type: "float", nullable: false),
                Longitude = table.Column<double>(type: "float", nullable: false),
                OrganizationID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                RequestedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceLocations", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceLocations_DeviceID",
            table: "DeviceLocations",
            column: "DeviceID");

        migrationBuilder.CreateTable(
            name: "DeviceLostModes",
            columns: table => new
            {
                DeviceID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                EnabledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EnabledBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Message = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                OrganizationID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Phone = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceLostModes", x => x.DeviceID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceLostModes_OrganizationID",
            table: "DeviceLostModes",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DeviceLostModes");

        migrationBuilder.DropTable(
            name: "DeviceLocations");
    }
}
