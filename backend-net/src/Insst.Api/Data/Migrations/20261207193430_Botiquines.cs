using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Botiquines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "botiquin_insumos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    tipo = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    nombre = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    minimo = table.Column<int>(type: "int", nullable: false),
                    unidad = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    presentacion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    controla_vencimiento = table.Column<bool>(type: "bit", nullable: false),
                    orden = table.Column<int>(type: "int", nullable: false),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_insumos", x => x.id);
                    table.CheckConstraint("CK_botiquin_insumos_tipo", "tipo IN (N'fijo', N'portatil')");
                });

            migrationBuilder.CreateTable(
                name: "botiquines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    codigo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    tipo = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    fundo_id = table.Column<long>(type: "bigint", nullable: true),
                    area_id = table.Column<long>(type: "bigint", nullable: true),
                    ubicacion = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    placa = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    marca = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    tipo_vehiculo = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    observaciones = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquines", x => x.id);
                    table.CheckConstraint("CK_botiquines_tipo", "tipo IN (N'fijo', N'portatil')");
                    table.ForeignKey(
                        name: "FK_botiquines_areas_area_id",
                        column: x => x.area_id,
                        principalTable: "areas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquines_fundos_fundo_id",
                        column: x => x.fundo_id,
                        principalTable: "fundos",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "botiquin_inspecciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    botiquin_id = table.Column<long>(type: "bigint", nullable: false),
                    anio = table.Column<short>(type: "smallint", nullable: false),
                    mes = table.Column<byte>(type: "tinyint", nullable: false),
                    fecha_inspeccion = table.Column<DateTime>(type: "datetime2", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: true),
                    inspeccionado_por = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    conforme = table.Column<bool>(type: "bit", nullable: false),
                    observaciones = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    foto = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    latitud = table.Column<decimal>(type: "decimal(9,6)", nullable: true),
                    longitud = table.Column<decimal>(type: "decimal(9,6)", nullable: true),
                    firma = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    revisado_por_user_id = table.Column<long>(type: "bigint", nullable: true),
                    revisado_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    revision_comentario = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    aviso_vencimiento_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_inspecciones", x => x.id);
                    table.CheckConstraint("CK_botiquin_inspecciones_mes", "mes BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_botiquin_inspecciones_botiquines_botiquin_id",
                        column: x => x.botiquin_id,
                        principalTable: "botiquines",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquin_inspecciones_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquin_inspecciones_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "botiquin_usos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    botiquin_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    descripcion = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    estado = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    validado_por_user_id = table.Column<long>(type: "bigint", nullable: true),
                    validado_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ip = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_usos", x => x.id);
                    table.CheckConstraint("CK_botiquin_usos_estado", "estado IN (N'pendiente', N'validado', N'rechazado')");
                    table.ForeignKey(
                        name: "FK_botiquin_usos_botiquines_botiquin_id",
                        column: x => x.botiquin_id,
                        principalTable: "botiquines",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquin_usos_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "botiquin_inspeccion_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    insumo_id = table.Column<long>(type: "bigint", nullable: true),
                    nombre_insumo = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    presentacion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    unidad = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    minimo = table.Column<int>(type: "int", nullable: false),
                    orden = table.Column<int>(type: "int", nullable: false),
                    cantidad = table.Column<int>(type: "int", nullable: false),
                    fecha_vencimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    cumple = table.Column<bool>(type: "bit", nullable: false),
                    vencido = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_inspeccion_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_botiquin_inspeccion_items_botiquin_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "botiquin_inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_botiquin_inspeccion_items_botiquin_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "botiquin_insumos",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "botiquin_uso_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    uso_id = table.Column<long>(type: "bigint", nullable: false),
                    insumo_id = table.Column<long>(type: "bigint", nullable: true),
                    nombre_insumo = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    cantidad = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_botiquin_uso_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_botiquin_uso_items_botiquin_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "botiquin_insumos",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_botiquin_uso_items_botiquin_usos_uso_id",
                        column: x => x.uso_id,
                        principalTable: "botiquin_usos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspeccion_items_inspeccion_id",
                table: "botiquin_inspeccion_items",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspeccion_items_insumo_id",
                table: "botiquin_inspeccion_items",
                column: "insumo_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspecciones_anio_mes",
                table: "botiquin_inspecciones",
                columns: new[] { "anio", "mes" });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspecciones_botiquin_id_anio_mes",
                table: "botiquin_inspecciones",
                columns: new[] { "botiquin_id", "anio", "mes" },
                unique: true,
                filter: "[deleted_at] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspecciones_local_id",
                table: "botiquin_inspecciones",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspecciones_personal_id",
                table: "botiquin_inspecciones",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_inspecciones_user_id",
                table: "botiquin_inspecciones",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_insumos_tipo_orden",
                table: "botiquin_insumos",
                columns: new[] { "tipo", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_uso_items_insumo_id",
                table: "botiquin_uso_items",
                column: "insumo_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_uso_items_uso_id",
                table: "botiquin_uso_items",
                column: "uso_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_usos_botiquin_id_created_at",
                table: "botiquin_usos",
                columns: new[] { "botiquin_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_usos_estado_created_at",
                table: "botiquin_usos",
                columns: new[] { "estado", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_botiquin_usos_personal_id_created_at",
                table: "botiquin_usos",
                columns: new[] { "personal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_botiquines_area_id",
                table: "botiquines",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquines_codigo",
                table: "botiquines",
                column: "codigo",
                unique: true,
                filter: "[deleted_at] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_botiquines_fundo_id",
                table: "botiquines",
                column: "fundo_id");

            migrationBuilder.CreateIndex(
                name: "IX_botiquines_tipo_activo",
                table: "botiquines",
                columns: new[] { "tipo", "activo" });

            // Permisos y carga inicial (insumos del estándar SCJ-EST-77 e inventario de botiquines).
            migrationBuilder.Sql(CargaInicial);
        }

        /// <summary>
        /// Permisos del módulo (asignados al Administrador), insumos de cada tipo según los Excel
        /// SIG-FR-055 versión 03 y el inventario de botiquines. Solo agrega lo que falta.
        /// </summary>
        private const string CargaInicial = """
            DECLARE @permisos TABLE (name nvarchar(255), description nvarchar(255), action nvarchar(255));
            INSERT INTO @permisos (name, description, action) VALUES
                (N'botiquines.view', N'Ver botiquines y sus inspecciones', N'view'),
                (N'botiquines.create', N'Crear botiquines e insumos', N'create'),
                (N'botiquines.update', N'Editar botiquines e insumos', N'update'),
                (N'botiquines.delete', N'Eliminar botiquines e insumos', N'delete'),
                (N'botiquines.inspeccionar', N'Registrar la inspección mensual de botiquines', N'inspeccionar'),
                (N'botiquines.validar', N'Validar los usos de botiquín y revisar inspecciones', N'validar');

            INSERT INTO permissions (name, description, resource, action, created_at, updated_at)
            SELECT p.name, p.description, N'botiquines', p.action, SYSUTCDATETIME(), SYSUTCDATETIME()
            FROM @permisos p
            WHERE NOT EXISTS (SELECT 1 FROM permissions x WHERE x.name = p.name);

            INSERT INTO role_permission (role_id, permission_id)
            SELECT r.id, p.id
            FROM roles r
            JOIN permissions p ON p.name IN (SELECT name FROM @permisos)
            WHERE r.name = N'Administrador'
              AND NOT EXISTS (SELECT 1 FROM role_permission x WHERE x.role_id = r.id AND x.permission_id = p.id);

            IF NOT EXISTS (SELECT 1 FROM botiquin_insumos)
            BEGIN
                INSERT INTO botiquin_insumos (tipo, nombre, minimo, unidad, presentacion, controla_vencimiento, orden, activo, created_at, updated_at) VALUES
                    (N'fijo', N'Guantes quirúrgicos', 2, N'pqts.', NULL, 1, 1, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Yodopovidona (solución antiséptica)', 1, N'und.', N'120 ml', 1, 2, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Agua oxigenada', 1, N'und.', N'120 ml', 1, 3, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Alcohol', 1, N'und.', N'250 ml', 1, 4, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Gasas esterilizadas', 5, N'pqts.', N'10 cm x 10 cm', 1, 5, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Apósitos', 8, N'pqts.', NULL, 1, 6, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Esparadrapo', 1, N'und.', N'5 cm x 4,5 m', 1, 7, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Venda elástica 3"', 2, N'und.', N'3" x 5 yardas', 1, 8, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Venda elástica 4"', 2, N'und.', N'4" x 5 yardas', 1, 9, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Algodón', 1, N'und.', N'100 g', 1, 10, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Venda triangular', 1, N'und.', NULL, 1, 11, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Paleta baja lengua', 10, N'und.', NULL, 1, 12, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Solución de cloruro de sodio', 1, N'und.', N'9/1000 x 1 litro', 1, 13, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Gasa tipo jelonet', 2, N'pqts.', NULL, 1, 14, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Frasco de colirio', 1, N'und.', N'10 ml', 1, 15, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Tijera punta roma', 1, N'und.', NULL, 0, 16, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'fijo', N'Pinza', 1, N'und.', NULL, 0, 17, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Alcohol', 1, N'und.', N'70°, 500 ml', 1, 1, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Jabón antiséptico', 1, N'und.', NULL, 1, 2, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Gasas esterilizadas', 20, N'pqts.', N'10 cm x 10 cm', 1, 3, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Apósitos esterilizados', 5, N'pqts.', N'10 cm x 10 cm', 1, 4, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Esparadrapo', 1, N'und.', N'2,5 cm x 5 m', 1, 5, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Venda elástica', 2, N'und.', N'4" x 5 yardas', 1, 6, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Bandas adhesivas', 20, N'und.', N'2,5 cm x 5 cm', 1, 7, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Tijera punta roma', 1, N'und.', NULL, 0, 8, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Guantes quirúrgicos', 1, N'par', N'talla 7 1/2', 1, 9, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'portatil', N'Algodón', 1, N'pqt.', N'50 g', 1, 10, 1, SYSUTCDATETIME(), SYSUTCDATETIME());
            END;

            IF NOT EXISTS (SELECT 1 FROM botiquines)
            BEGIN
                DECLARE @chilca bigint = COALESCE(
                    (SELECT TOP 1 id FROM fundos WHERE deleted_at IS NULL AND nombre = N'SEDE CHILCA'),
                    (SELECT TOP 1 id FROM fundos WHERE deleted_at IS NULL AND nombre LIKE N'%CHILCA%' ORDER BY id));
                DECLARE @miraflores bigint =
                    (SELECT TOP 1 id FROM fundos WHERE deleted_at IS NULL AND nombre LIKE N'%MIRAFLORES%' ORDER BY id);

                INSERT INTO botiquines (codigo, tipo, fundo_id, ubicacion, placa, marca, tipo_vehiculo, activo, created_at, updated_at) VALUES
                    (N'BOT-0001', N'fijo', @chilca, N'Garita', NULL, NULL, NULL, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BOT-0002', N'fijo', @chilca, N'Almacén central', NULL, NULL, NULL, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BOT-0003', N'fijo', @chilca, N'Eslingas', NULL, NULL, NULL, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BOT-0004', N'fijo', @chilca, N'Planta UGP', NULL, NULL, NULL, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BOT-MR01', N'fijo', @miraflores, N'Oficinas Miraflores', NULL, NULL, NULL, 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2601', N'portatil', NULL, NULL, N'ANQ-880', N'TOYOTA', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2602', N'portatil', NULL, NULL, N'ANR-797', N'TOYOTA', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2603', N'portatil', NULL, NULL, N'AVG-307', N'HYUNDAI', N'Minivan', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2604', N'portatil', NULL, NULL, N'CDH-553', N'RENAULT', N'Microbús', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2605', N'portatil', NULL, NULL, N'CDJ-220', N'HYUNDAI', N'Minibús', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2606', N'portatil', NULL, NULL, N'ACA-831', N'HINO', N'Camión', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2607', N'portatil', NULL, NULL, N'BDO-832', N'HINO', N'Camión', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2608', N'portatil', NULL, NULL, N'BXJ-915', N'HYUNDAI', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2609', N'portatil', NULL, NULL, N'AZN-824', N'TOYOTA', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2610', N'portatil', NULL, NULL, N'BTC-944', N'TOYOTA', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2611', N'portatil', NULL, NULL, N'BMC-805', N'TOYOTA', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2612', N'portatil', NULL, NULL, N'CJA-703', N'HYUNDAI', N'Camión', 1, SYSUTCDATETIME(), SYSUTCDATETIME()),
                    (N'BTMV2613', N'portatil', NULL, NULL, N'CBF-814', N'MITSUBISHI', N'Camioneta', 1, SYSUTCDATETIME(), SYSUTCDATETIME());
            END;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE rp FROM role_permission rp JOIN permissions p ON p.id = rp.permission_id WHERE p.name LIKE N'botiquines.%';
                DELETE FROM permissions WHERE name LIKE N'botiquines.%';
                """);

            migrationBuilder.DropTable(
                name: "botiquin_inspeccion_items");

            migrationBuilder.DropTable(
                name: "botiquin_uso_items");

            migrationBuilder.DropTable(
                name: "botiquin_inspecciones");

            migrationBuilder.DropTable(
                name: "botiquin_insumos");

            migrationBuilder.DropTable(
                name: "botiquin_usos");

            migrationBuilder.DropTable(
                name: "botiquines");
        }
    }
}
