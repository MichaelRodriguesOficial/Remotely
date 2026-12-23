using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Políticas por grupo e ligação das implantações com a política.</summary>
public partial class Add_GroupPolicies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PolicyID",
            table: "DeployJobs",
            type: "TEXT",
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
                ID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                GroupIds = table.Column<string>(type: "TEXT", nullable: false),
                Items = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                OrganizationID = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ReapplyHours = table.Column<int>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<string>(type: "TEXT", nullable: false),
                UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                WindowEnd = table.Column<string>(type: "TEXT", maxLength: 5, nullable: true),
                WindowStart = table.Column<string>(type: "TEXT", maxLength: 5, nullable: true)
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
