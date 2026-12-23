using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.SqlServer;

/// <summary>Políticas por grupo e ligação das implantações com a política.</summary>
public partial class Add_GroupPolicies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PolicyID",
            table: "DeployJobs",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DeployJobs_PolicyID",
            table: "DeployJobs",
            column: "PolicyID");

        migrationBuilder.CreateTable(
            name: "GroupPolicies",
            columns: table => new
            {
                ID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                GroupIds = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Items = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                OrganizationID = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                ReapplyHours = table.Column<int>(type: "int", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                WindowEnd = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                WindowStart = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GroupPolicies", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GroupPolicies_OrganizationID",
            table: "GroupPolicies",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DeployJobs_PolicyID",
            table: "DeployJobs");

        migrationBuilder.DropColumn(
            name: "PolicyID",
            table: "DeployJobs");

        migrationBuilder.DropTable(
            name: "GroupPolicies");
    }
}
