using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Pedidos de apagar dados à distância.</summary>
public partial class Add_RemoteWipe : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RemoteWipeJobs",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CanceledBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Request = table.Column<string>(type: "text", nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RequestedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Result = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RemoteWipeJobs", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RemoteWipeJobs_DeviceID",
            table: "RemoteWipeJobs",
            column: "DeviceID");

        migrationBuilder.CreateIndex(
            name: "IX_RemoteWipeJobs_OrganizationID",
            table: "RemoteWipeJobs",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RemoteWipeJobs");
    }
}
