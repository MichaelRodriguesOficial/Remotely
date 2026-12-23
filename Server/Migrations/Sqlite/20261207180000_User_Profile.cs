using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.Sqlite;

/// <summary>Cadastro dos usuários: nome, sobrenome, matrícula, cargo, departamento, celular, endereço, observações, criação e último acesso.</summary>
public partial class User_Profile : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Address",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "City",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreatedAt",
            table: "RemotelyUsers",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Department",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EmployeeId",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FirstName",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "JobTitle",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastLoginAt",
            table: "RemotelyUsers",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastName",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MobilePhone",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PostalCode",
            table: "RemotelyUsers",
            type: "TEXT",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "State",
            table: "RemotelyUsers",
            type: "TEXT",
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
