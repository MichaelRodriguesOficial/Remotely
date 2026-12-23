using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Relatórios agendados por e-mail ou webhook.</summary>
public partial class Add_ReportSchedules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReportSchedules",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Day = table.Column<int>(type: "integer", nullable: false),
                DeviceGroupID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                EmailTo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                Frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Hour = table.Column<int>(type: "integer", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                LastResult = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastSuccess = table.Column<bool>(type: "boolean", nullable: false),
                Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                NextRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WebhookSecret = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                WebhookUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportSchedules", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReportSchedules_OrganizationID",
            table: "ReportSchedules",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReportSchedules");
    }
}
