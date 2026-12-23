using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Cadastro dos usuários: nome, sobrenome, matrícula, cargo, departamento, celular, endereço, observações, criação e último acesso.</summary>
public partial class User_Profile : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Address",
            table: "RemotelyUsers",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "City",
            table: "RemotelyUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "RemotelyUsers",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Department",
            table: "RemotelyUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EmployeeId",
            table: "RemotelyUsers",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FirstName",
            table: "RemotelyUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "JobTitle",
            table: "RemotelyUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LastLoginAt",
            table: "RemotelyUsers",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastName",
            table: "RemotelyUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MobilePhone",
            table: "RemotelyUsers",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            table: "RemotelyUsers",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PostalCode",
            table: "RemotelyUsers",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "State",
            table: "RemotelyUsers",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Address",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "City",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "Department",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "EmployeeId",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "FirstName",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "JobTitle",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "LastLoginAt",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "LastName",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "MobilePhone",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "Notes",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "PostalCode",
            table: "RemotelyUsers");

        migrationBuilder.DropColumn(
            name: "State",
            table: "RemotelyUsers");
    }
}
