using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FirmaSedeOtroAuditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "firma_digital",
                table: "responsable_registro",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(255)",
                oldMaxLength: 255,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sede_otro",
                table: "inspecciones",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "auditoria_inspecciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: true),
                    usuario = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    accion = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    detalle = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auditoria_inspecciones", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "firmas_guardadas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    firma = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    consentimiento_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    consentimiento_version = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    consentimiento_ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_firmas_guardadas", x => x.id);
                    table.ForeignKey(
                        name: "FK_firmas_guardadas_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_auditoria_inspecciones_created_at",
                table: "auditoria_inspecciones",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_auditoria_inspecciones_inspeccion_id_created_at",
                table: "auditoria_inspecciones",
                columns: new[] { "inspeccion_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_firmas_guardadas_personal_id",
                table: "firmas_guardadas",
                column: "personal_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "auditoria_inspecciones");

            migrationBuilder.DropTable(
                name: "firmas_guardadas");

            migrationBuilder.DropColumn(
                name: "sede_otro",
                table: "inspecciones");

            migrationBuilder.AlterColumn<string>(
                name: "firma_digital",
                table: "responsable_registro",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);
        }
    }
}
