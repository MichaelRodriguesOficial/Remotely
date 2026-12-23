using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Políticas por grupo e ligação das implantações com a política.</summary>
public partial class Add_GroupPolicies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PolicyID",
            table: "DeployJobs",
            type: "character varying(64)",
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
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                GroupIds = table.Column<string>(type: "text", nullable: false),
                Items = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReapplyHours = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                WindowEnd = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                WindowStart = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true)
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
