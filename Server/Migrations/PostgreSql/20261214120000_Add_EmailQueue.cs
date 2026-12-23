using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitaris.Server.Migrations.PostgreSql;

/// <summary>Fila de e-mails (Servidor › Fila de e-mails): o que está para sair, o que saiu e o que falhou.</summary>
public partial class Add_EmailQueue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EmailQueue",
            columns: table => new
            {
                AttachmentNames = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                AttachmentsJson = table.Column<string>(type: "text", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                Body = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsSensitive = table.Column<bool>(type: "boolean", nullable: false),
                LastAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                OrganizationID = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ReplyTo = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Source = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                Status = table.Column<int>(type: "integer", nullable: false),
                Subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                To = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailQueue", x => x.ID);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmailQueue_CreatedAt",
            table: "EmailQueue",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_EmailQueue_Status_NextAttemptAt",
            table: "EmailQueue",
            columns: new[] { "Status", "NextAttemptAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EmailQueue");
    }
}
