using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Atividade da organização: quem mudou o quê.</summary>
public partial class Add_OrganizationAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OrganizationAuditEntries",
            columns: table => new
            {
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Area = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Details = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Success = table.Column<bool>(type: "boolean", nullable: false),
                Target = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrganizationAuditEntries", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationAuditEntries_OrganizationID",
            table: "OrganizationAuditEntries",
            column: "OrganizationID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrganizationAuditEntries");
    }
}
