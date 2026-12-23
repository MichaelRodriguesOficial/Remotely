using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Distribuição de software: pacotes, instaladores, distribuições e situação por computador.</summary>
public partial class Add_SoftwareDeployment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeployPackages",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Definition = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Platform = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeployPackages", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeployPackages_OrganizationID",
            table: "DeployPackages",
            column: "OrganizationID");

        migrationBuilder.CreateTable(
            name: "DeployFiles",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeployFiles", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeployFiles_OrganizationID",
            table: "DeployFiles",
            column: "OrganizationID");

        migrationBuilder.CreateTable(
            name: "DeployJobs",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Definition = table.Column<string>(type: "text", nullable: false),
                EndAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Operation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PackageID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PackageName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                PackageVersion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Platform = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ReapplyHours = table.Column<int>(type: "integer", nullable: false),
                RetryMinutes = table.Column<int>(type: "integer", nullable: false),
                StartAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Targets = table.Column<string>(type: "text", nullable: false),
                WindowEnd = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                WindowStart = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeployJobs", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeployJobs_OrganizationID_Status",
            table: "DeployJobs",
            columns: new[] { "OrganizationID", "Status" });

        migrationBuilder.CreateTable(
            name: "DeployJobTargets",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeviceID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                JobID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LastAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Log = table.Column<string>(type: "text", nullable: true),
                Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RebootRequired = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeployJobTargets", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeployJobTargets_DeviceID",
            table: "DeployJobTargets",
            column: "DeviceID");

        migrationBuilder.CreateIndex(
            name: "IX_DeployJobTargets_JobID_DeviceID",
            table: "DeployJobTargets",
            columns: new[] { "JobID", "DeviceID" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DeployJobTargets");

        migrationBuilder.DropTable(
            name: "DeployJobs");

        migrationBuilder.DropTable(
            name: "DeployFiles");

        migrationBuilder.DropTable(
            name: "DeployPackages");
    }
}
