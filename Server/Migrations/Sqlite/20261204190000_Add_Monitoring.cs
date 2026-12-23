using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Monitoramento: regras, incidentes e janelas de manutenção.</summary>
public partial class Add_Monitoring : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MonitorRules",
            columns: table => new
            {
                ID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                CreateAlert = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                DeviceGroupID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                EmailTo = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                Minutes = table.Column<int>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                NotifyResolved = table.Column<bool>(type: "INTEGER", nullable: false),
                OrganizationID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                RemindMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                Severity = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                Target = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                Threshold = table.Column<double>(type: "REAL", nullable: false),
                UpdatedAt = table.Column<string>(type: "TEXT", nullable: false),
                WebhookSecret = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                WebhookUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MonitorRules", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MonitorRules_OrganizationID",
            table: "MonitorRules",
            column: "OrganizationID");

        migrationBuilder.CreateTable(
            name: "MonitorIncidents",
            columns: table => new
            {
                ID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                AcknowledgedAt = table.Column<string>(type: "TEXT", nullable: true),
                AcknowledgedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                DeviceID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                DeviceName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                LastNotifiedAt = table.Column<string>(type: "TEXT", nullable: true),
                LastSeenAt = table.Column<string>(type: "TEXT", nullable: false),
                Message = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                OpenedAt = table.Column<string>(type: "TEXT", nullable: true),
                OrganizationID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ResolvedAt = table.Column<string>(type: "TEXT", nullable: true),
                RuleID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                RuleName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Severity = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                StartedAt = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<double>(type: "REAL", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MonitorIncidents", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MonitorIncidents_OrganizationID_ResolvedAt",
            table: "MonitorIncidents",
            columns: new[] { "OrganizationID", "ResolvedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MonitorIncidents_RuleID_DeviceID",
            table: "MonitorIncidents",
            columns: new[] { "RuleID", "DeviceID" });

        migrationBuilder.CreateTable(
            name: "MaintenanceWindows",
            columns: table => new
            {
                ID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                DeviceGroupID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                DeviceID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                EndsAt = table.Column<string>(type: "TEXT", nullable: true),
                Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                OrganizationID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                StartsAt = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaintenanceWindows", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MaintenanceWindows_OrganizationID",
            table: "MaintenanceWindows",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MaintenanceWindows");

        migrationBuilder.DropTable(
            name: "MonitorIncidents");

        migrationBuilder.DropTable(
            name: "MonitorRules");
    }
}
