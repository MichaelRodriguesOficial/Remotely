using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Implantações de script e repetição (todo dia, toda semana...).</summary>
public partial class Add_DeployJobKindAndRepeat : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Kind",
            table: "DeployJobs",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "package");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NextRunAt",
            table: "DeployJobs",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RepeatInterval",
            table: "DeployJobs",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceId",
            table: "DeployJobs",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Kind",
            table: "DeployJobs");

        migrationBuilder.DropColumn(
            name: "NextRunAt",
            table: "DeployJobs");

        migrationBuilder.DropColumn(
            name: "RepeatInterval",
            table: "DeployJobs");

        migrationBuilder.DropColumn(
            name: "SourceId",
            table: "DeployJobs");
    }
}
