using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FormatoMovitecnica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_inspecciones_tipo_inspeccion",
                table: "inspecciones");

            migrationBuilder.AddColumn<long>(
                name: "area_id",
                table: "resultados_inspeccion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "comentarios",
                table: "resultados_inspeccion",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "numero_trabajadores",
                table: "fundos",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_area_id",
                table: "resultados_inspeccion",
                column: "area_id");

            migrationBuilder.AddCheckConstraint(
                name: "CK_inspecciones_tipo_inspeccion",
                table: "inspecciones",
                sql: "tipo_inspeccion IN (N'Planeada', N'No Planeada', N'Gerencia', N'Comité SST', N'Otro')");

            migrationBuilder.AddForeignKey(
                name: "FK_resultados_inspeccion_areas_area_id",
                table: "resultados_inspeccion",
                column: "area_id",
                principalTable: "areas",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_resultados_inspeccion_areas_area_id",
                table: "resultados_inspeccion");

            migrationBuilder.DropIndex(
                name: "IX_resultados_inspeccion_area_id",
                table: "resultados_inspeccion");

            migrationBuilder.DropCheckConstraint(
                name: "CK_inspecciones_tipo_inspeccion",
                table: "inspecciones");

            migrationBuilder.DropColumn(
                name: "area_id",
                table: "resultados_inspeccion");

            migrationBuilder.DropColumn(
                name: "comentarios",
                table: "resultados_inspeccion");

            migrationBuilder.DropColumn(
                name: "numero_trabajadores",
                table: "fundos");

            migrationBuilder.AddCheckConstraint(
                name: "CK_inspecciones_tipo_inspeccion",
                table: "inspecciones",
                sql: "tipo_inspeccion IN (N'Planeada', N'No Planeada', N'Otro')");
        }
    }
}
