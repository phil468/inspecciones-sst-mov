using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EstadosAbiertoCerrado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_resultados_estado",
                table: "resultados_inspeccion");

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_limite",
                table: "resultados_inspeccion",
                type: "date",
                nullable: true);

            // Datos existentes.
            // 1. fecha_cierre era el plazo calculado: pasa a fecha_limite. En los abiertos se vacía; en los
            //    cerrados se conserva como fecha de cierre.
            // EXEC: el script idempotente va en un solo lote, y la columna recién creada aún no existe al compilarlo.
            migrationBuilder.Sql("EXEC(N'UPDATE resultados_inspeccion SET fecha_limite = fecha_cierre WHERE fecha_limite IS NULL;');");
            // 2. Estados anteriores → Abierto / Cerrado.
            migrationBuilder.Sql("""
                UPDATE resultados_inspeccion SET estado = N'Abierto', fecha_cierre = NULL
                WHERE estado IN (N'Pendiente', N'En Proceso');
                """);
            migrationBuilder.Sql("""
                UPDATE resultados_inspeccion SET estado = N'Cerrado'
                WHERE estado IN (N'Ejecutado', N'Cumplimiento', N'Buena Práctica');
                """);
            // 3. Ya no hay responsables de levantamiento: si el hallazgo no tenía responsable, pasa a serlo
            //    el primero de levantamiento (las tablas se conservan como historial).
            migrationBuilder.Sql("""
                UPDATE r SET r.responsable_id = l.personal_id
                FROM resultados_inspeccion r
                CROSS APPLY (SELECT TOP 1 x.personal_id FROM resultado_responsables_levantamiento x
                             WHERE x.resultado_id = r.id AND x.deleted_at IS NULL ORDER BY x.id) l
                WHERE r.responsable_id IS NULL;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_resultados_estado",
                table: "resultados_inspeccion",
                sql: "estado IN (N'Abierto', N'Cerrado')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_resultados_estado",
                table: "resultados_inspeccion");

            // Aproximado: no se puede saber cuál de los estados anteriores tenía cada uno.
            migrationBuilder.Sql("EXEC(N'UPDATE resultados_inspeccion SET estado = N''Pendiente'', fecha_cierre = fecha_limite WHERE estado = N''Abierto'';');");
            migrationBuilder.Sql("UPDATE resultados_inspeccion SET estado = N'Ejecutado' WHERE estado = N'Cerrado';");

            migrationBuilder.DropColumn(
                name: "fecha_limite",
                table: "resultados_inspeccion");

            migrationBuilder.AddCheckConstraint(
                name: "CK_resultados_estado",
                table: "resultados_inspeccion",
                sql: "estado IN (N'Pendiente', N'En Proceso', N'Ejecutado', N'Cerrado', N'Cumplimiento', N'Buena Práctica')");
        }
    }
}
