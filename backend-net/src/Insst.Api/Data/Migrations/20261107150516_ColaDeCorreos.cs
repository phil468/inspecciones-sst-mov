using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ColaDeCorreos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "intentos",
                table: "notification_logs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "proximo_intento_at",
                table: "notification_logs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_notification_logs_canal_estado_proximo_intento_at",
                table: "notification_logs",
                columns: new[] { "canal", "estado", "proximo_intento_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notification_logs_canal_estado_proximo_intento_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "intentos",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "proximo_intento_at",
                table: "notification_logs");
        }
    }
}
