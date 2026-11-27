using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ResponsablesSistema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "destinatarios_sistema",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    email = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    nombre = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_destinatarios_sistema", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_destinatarios_sistema_email",
                table: "destinatarios_sistema",
                column: "email",
                unique: true);

            // Primer responsable del sistema: recibe el reporte diario y los avisos de salud.
            migrationBuilder.Sql(@"IF NOT EXISTS (SELECT 1 FROM destinatarios_sistema WHERE email = N'programador.sistemas@movitecnica.com.pe')
    INSERT INTO destinatarios_sistema (email, nombre, activo, created_at, updated_at)
    VALUES (N'programador.sistemas@movitecnica.com.pe', N'Programador de sistemas', 1, SYSUTCDATETIME(), SYSUTCDATETIME());");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "destinatarios_sistema");
        }
    }
}
