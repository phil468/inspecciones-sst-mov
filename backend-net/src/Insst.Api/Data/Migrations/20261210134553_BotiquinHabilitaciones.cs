using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BotiquinHabilitaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "avisos_botiquin",
                table: "destinatarios_sistema",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "reporte_sistema",
                table: "destinatarios_sistema",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "botiquin_habilitaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    botiquin_id = table.Column<long>(type: "bigint", nullable: true),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: false),
                    habilitado_por_user_id = table.Column<long>(type: "bigint", nullable: false),
                    revocada_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    revocada_por_user_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_habilitaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_botiquin_habilitaciones_botiquines_botiquin_id",
                        column: x => x.botiquin_id,
                        principalTable: "botiquines",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquin_habilitaciones_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_habilitaciones_botiquin_id",
                table: "botiquin_habilitaciones",
                column: "botiquin_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_habilitaciones_personal_id_hasta",
                table: "botiquin_habilitaciones",
                columns: new[] { "personal_id", "hasta" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "botiquin_habilitaciones");

            migrationBuilder.DropColumn(
                name: "avisos_botiquin",
                table: "destinatarios_sistema");

            migrationBuilder.DropColumn(
                name: "reporte_sistema",
                table: "destinatarios_sistema");
        }
    }
}
