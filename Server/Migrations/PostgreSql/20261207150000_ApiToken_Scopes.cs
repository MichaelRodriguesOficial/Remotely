using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Chaves de API: permissões, validade, desativar, quem criou e uso.</summary>
public partial class ApiToken_Scopes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "ApiTokens",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreatedBy",
            table: "ApiTokens",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "Disabled",
            table: "ApiTokens",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ExpiresAt",
            table: "ApiTokens",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastUsedIp",
            table: "ApiTokens",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Scopes",
            table: "ApiTokens",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "UseCount",
            table: "ApiTokens",
            type: "bigint",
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
