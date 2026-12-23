using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Opção "ver computadores sem grupo" do usuário (ligada para todos, como o padrão novo).</summary>
public partial class User_SeeUngroupedDevices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "SeeUngroupedDevices",
            table: "RemotelyUsers",
            type: "boolean",
            nullable: false,
            defaultValue: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SeeUngroupedDevices",
            table: "RemotelyUsers");
    }
}
