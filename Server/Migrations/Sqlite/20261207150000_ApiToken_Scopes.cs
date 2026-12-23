using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Chaves de API: permissões, validade, desativar, quem criou e uso.</summary>
public partial class ApiToken_Scopes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CreatedAt",
            table: "ApiTokens",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreatedBy",
            table: "ApiTokens",
            type: "TEXT",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "Disabled",
            table: "ApiTokens",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "ExpiresAt",
            table: "ApiTokens",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastUsedIp",
            table: "ApiTokens",
            type: "TEXT",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Scopes",
            table: "ApiTokens",
            type: "TEXT",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "UseCount",
            table: "ApiTokens",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "CreatedBy",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "Disabled",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "ExpiresAt",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "LastUsedIp",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "Scopes",
            table: "ApiTokens");

        migrationBuilder.DropColumn(
            name: "UseCount",
            table: "ApiTokens");
    }
}
