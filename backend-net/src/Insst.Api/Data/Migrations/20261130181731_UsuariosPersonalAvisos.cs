using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class UsuariosPersonalAvisos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "debe_cambiar_clave",
                table: "users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "email_anterior",
                table: "users",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "emergencia",
                table: "users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "inactivado_at",
                table: "users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cargo",
                table: "notification_logs",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "correo",
                table: "notification_logs",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "destinatario",
                table: "notification_logs",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "enviado_at",
                table: "notification_logs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "enviado_por",
                table: "notification_logs",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "enviado_por_user_id",
                table: "notification_logs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rol",
                table: "notification_logs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "debe_cambiar_clave",
                table: "users");

            migrationBuilder.DropColumn(
                name: "email_anterior",
                table: "users");

            migrationBuilder.DropColumn(
                name: "emergencia",
                table: "users");

            migrationBuilder.DropColumn(
                name: "inactivado_at",
                table: "users");

            migrationBuilder.DropColumn(
                name: "cargo",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "correo",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "destinatario",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "enviado_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "enviado_por",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "enviado_por_user_id",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "rol",
                table: "notification_logs");
        }
    }
}
