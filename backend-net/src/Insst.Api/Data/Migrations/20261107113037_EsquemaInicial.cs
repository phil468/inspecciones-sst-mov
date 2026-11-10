using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EsquemaInicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "api_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<long>(type: "bigint", nullable: true),
                    access_token = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    token_type = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    expires_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    refresh_token = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_api_tokens", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "campanias",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    nombre = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    anio_inicio = table.Column<short>(type: "smallint", nullable: false),
                    anio_fin = table.Column<short>(type: "smallint", nullable: false),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campanias", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "empresas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    razon_social = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    ruc = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    domicilio = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    actividad_economica = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    idempresa_nisira = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_empresas", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fundos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    nombre = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ubicacion = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fundos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "nivel_jerarquicos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nivel_jerarquicos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notification_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: true),
                    personal_id = table.Column<long>(type: "bigint", nullable: true),
                    canal = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    estado = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    motivo = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    detalles = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    resultados_count = table.Column<int>(type: "int", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_logs", x => x.id);
                    table.CheckConstraint("CK_notification_logs_detalles", "detalles IS NULL OR ISJSON(detalles) = 1");
                });

            migrationBuilder.CreateTable(
                name: "permissions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    resource = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    action = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_permissions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "personal_access_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    tokenable_type = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    tokenable_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    token = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    abilities = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    last_used_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    expires_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_personal_access_tokens", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tipo_de_puestos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    nivel_jerarquico_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_de_puestos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "areas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    empresa_id = table.Column<long>(type: "bigint", nullable: false),
                    idarea_nisira = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    centro_costo = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_areas", x => x.id);
                    table.ForeignKey(
                        name: "FK_areas_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "cargos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    idcargo_nisira = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    fechacreacion_nisira = table.Column<DateOnly>(type: "date", nullable: true),
                    empresa_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo_de_puesto_id = table.Column<long>(type: "bigint", nullable: true),
                    reporta_a = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cargos", x => x.id);
                    table.ForeignKey(
                        name: "FK_cargos_cargos_reporta_a",
                        column: x => x.reporta_a,
                        principalTable: "cargos",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_cargos_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "planillas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    idplanilla_nisira = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    empresa_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_planillas", x => x.id);
                    table.ForeignKey(
                        name: "FK_planillas_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tipo_de_personal",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    idtipopersonal_nisira = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    empresa_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_de_personal", x => x.id);
                    table.ForeignKey(
                        name: "FK_tipo_de_personal_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tipo_de_trabajador",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    idtipotrabajador_nisira = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    empresa_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_de_trabajador", x => x.id);
                    table.ForeignKey(
                        name: "FK_tipo_de_trabajador_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "role_permission",
                columns: table => new
                {
                    role_id = table.Column<long>(type: "bigint", nullable: false),
                    permission_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_permission", x => new { x.role_id, x.permission_id });
                    table.ForeignKey(
                        name: "FK_role_permission_permissions_permission_id",
                        column: x => x.permission_id,
                        principalTable: "permissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_role_permission_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "personal",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    dni = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    nombres = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    apellido_paterno = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    apellido_materno = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    empresa_id = table.Column<long>(type: "bigint", nullable: true),
                    area_id = table.Column<long>(type: "bigint", nullable: true),
                    cargo_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo_de_trabajador_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo_de_personal_id = table.Column<long>(type: "bigint", nullable: true),
                    planilla_id = table.Column<long>(type: "bigint", nullable: true),
                    reporta_a = table.Column<long>(type: "bigint", nullable: true),
                    correo_empresa = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    celular_empresa = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    genero = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: true),
                    sexo = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: true),
                    fecha_ingreso = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_cese = table.Column<DateOnly>(type: "date", nullable: true),
                    estado = table.Column<byte>(type: "tinyint", nullable: false),
                    inspector = table.Column<bool>(type: "bit", nullable: false),
                    seleccionado = table.Column<byte>(type: "tinyint", nullable: false),
                    cesado = table.Column<byte>(type: "tinyint", nullable: false),
                    importado = table.Column<byte>(type: "tinyint", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_personal", x => x.id);
                    table.ForeignKey(
                        name: "FK_personal_areas_area_id",
                        column: x => x.area_id,
                        principalTable: "areas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_cargos_cargo_id",
                        column: x => x.cargo_id,
                        principalTable: "cargos",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_personal_reporta_a",
                        column: x => x.reporta_a,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_planillas_planilla_id",
                        column: x => x.planilla_id,
                        principalTable: "planillas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_tipo_de_personal_tipo_de_personal_id",
                        column: x => x.tipo_de_personal_id,
                        principalTable: "tipo_de_personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_personal_tipo_de_trabajador_tipo_de_trabajador_id",
                        column: x => x.tipo_de_trabajador_id,
                        principalTable: "tipo_de_trabajador",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    personal_id = table.Column<long>(type: "bigint", nullable: true),
                    name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    email = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    microsoft_id = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    avatar = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    activo = table.Column<bool>(type: "bit", nullable: false),
                    email_verified_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    password = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    remember_token = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.ForeignKey(
                        name: "FK_users_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "inspecciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    empresa_id = table.Column<long>(type: "bigint", nullable: false),
                    area_id = table.Column<long>(type: "bigint", nullable: true),
                    fundo_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo_inspeccion = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    tipo_inspeccion_otro = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    vigencia_desde = table.Column<DateTime>(type: "datetime2", nullable: true),
                    vigencia_hasta = table.Column<DateTime>(type: "datetime2", nullable: true),
                    razon_social = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    ruc = table.Column<string>(type: "nvarchar(11)", maxLength: 11, nullable: true),
                    domicilio = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    actividad_economica = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    zona_inspeccionada = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    numero_registro = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    fecha_hora_inspeccion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    comentario = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    objetivo = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    descripcion_causa = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    conclusiones_recomendaciones = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    synced = table.Column<bool>(type: "bit", nullable: false),
                    synced_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    server_updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inspecciones", x => x.id);
                    table.CheckConstraint("CK_inspecciones_tipo_inspeccion", "tipo_inspeccion IN (N'Planeada', N'No Planeada', N'Otro')");
                    table.ForeignKey(
                        name: "FK_inspecciones_areas_area_id",
                        column: x => x.area_id,
                        principalTable: "areas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_inspecciones_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_inspecciones_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "push_notification_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    token = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    platform = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    device_id = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    active = table.Column<bool>(type: "bit", nullable: false),
                    last_used_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_push_notification_tokens", x => x.id);
                    table.ForeignKey(
                        name: "FK_push_notification_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "registros",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    local_id = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    campania_id = table.Column<long>(type: "bigint", nullable: false),
                    fundo_id = table.Column<long>(type: "bigint", nullable: false),
                    cantidad = table.Column<decimal>(type: "decimal(10,2)", nullable: false),
                    numero_tractor = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    observaciones = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    fecha_registro = table.Column<DateTime>(type: "datetime2", nullable: false),
                    synced = table.Column<bool>(type: "bit", nullable: false),
                    synced_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_registros", x => x.id);
                    table.ForeignKey(
                        name: "FK_registros_campanias_campania_id",
                        column: x => x.campania_id,
                        principalTable: "campanias",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_registros_fundos_fundo_id",
                        column: x => x.fundo_id,
                        principalTable: "fundos",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_registros_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "user_role",
                columns: table => new
                {
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    role_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_role", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "FK_user_role_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_role_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inspeccion_areas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    area_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inspeccion_areas", x => x.id);
                    table.ForeignKey(
                        name: "FK_inspeccion_areas_areas_area_id",
                        column: x => x.area_id,
                        principalTable: "areas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_inspeccion_areas_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inspeccion_inspectores",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_firma = table.Column<DateOnly>(type: "date", nullable: true),
                    firma_digital = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inspeccion_inspectores", x => x.id);
                    table.ForeignKey(
                        name: "FK_inspeccion_inspectores_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_inspeccion_inspectores_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "inspeccion_responsables_area",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    area_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inspeccion_responsables_area", x => x.id);
                    table.ForeignKey(
                        name: "FK_inspeccion_responsables_area_areas_area_id",
                        column: x => x.area_id,
                        principalTable: "areas",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_inspeccion_responsables_area_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_inspeccion_responsables_area_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "responsable_registro",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_firma = table.Column<DateOnly>(type: "date", nullable: true),
                    firma_digital = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_responsable_registro", x => x.id);
                    table.ForeignKey(
                        name: "FK_responsable_registro_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_responsable_registro_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "resultados_inspeccion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    inspeccion_id = table.Column<long>(type: "bigint", nullable: false),
                    responsable_id = table.Column<long>(type: "bigint", nullable: true),
                    descripcion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    registro_fotografico_inicial = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    foto_inicial_estado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    foto_inicial_comentario = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    foto_inicial_aprobador_id = table.Column<long>(type: "bigint", nullable: true),
                    foto_inicial_aprobada_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    nivel_riesgo = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    accion_tomar = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    estado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    fecha_cierre = table.Column<DateOnly>(type: "date", nullable: true),
                    registro_fotografico_final = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    foto_final_estado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    foto_final_comentario = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    foto_final_aprobador_id = table.Column<long>(type: "bigint", nullable: true),
                    foto_final_aprobada_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    synced = table.Column<bool>(type: "bit", nullable: false),
                    synced_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultados_inspeccion", x => x.id);
                    table.CheckConstraint("CK_resultados_estado", "estado IN (N'Pendiente', N'En Proceso', N'Ejecutado', N'Cerrado', N'Cumplimiento', N'Buena Práctica')");
                    table.CheckConstraint("CK_resultados_foto_final_estado", "foto_final_estado IS NULL OR foto_final_estado IN (N'pendiente', N'aprobada', N'rechazada')");
                    table.CheckConstraint("CK_resultados_foto_inicial_estado", "foto_inicial_estado IS NULL OR foto_inicial_estado IN (N'pendiente', N'aprobada', N'rechazada')");
                    table.CheckConstraint("CK_resultados_nivel_riesgo", "nivel_riesgo IN (N'Alto', N'Medio', N'Bajo')");
                    table.ForeignKey(
                        name: "FK_resultados_inspeccion_inspecciones_inspeccion_id",
                        column: x => x.inspeccion_id,
                        principalTable: "inspecciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_resultados_inspeccion_personal_foto_final_aprobador_id",
                        column: x => x.foto_final_aprobador_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_resultados_inspeccion_personal_foto_inicial_aprobador_id",
                        column: x => x.foto_inicial_aprobador_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_resultados_inspeccion_personal_responsable_id",
                        column: x => x.responsable_id,
                        principalTable: "personal",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "resultado_responsables",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    resultado_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_responsables", x => x.id);
                    table.ForeignKey(
                        name: "FK_resultado_responsables_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_resultado_responsables_resultados_inspeccion_resultado_id",
                        column: x => x.resultado_id,
                        principalTable: "resultados_inspeccion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "resultado_responsables_levantamiento",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    resultado_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_responsables_levantamiento", x => x.id);
                    table.ForeignKey(
                        name: "FK_resultado_responsables_levantamiento_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_resultado_responsables_levantamiento_resultados_inspeccion_resultado_id",
                        column: x => x.resultado_id,
                        principalTable: "resultados_inspeccion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "resultado_visores",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    resultado_id = table.Column<long>(type: "bigint", nullable: false),
                    personal_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    local_id = table.Column<string>(type: "char(36)", unicode: false, fixedLength: true, maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_visores", x => x.id);
                    table.ForeignKey(
                        name: "FK_resultado_visores_personal_personal_id",
                        column: x => x.personal_id,
                        principalTable: "personal",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_resultado_visores_resultados_inspeccion_resultado_id",
                        column: x => x.resultado_id,
                        principalTable: "resultados_inspeccion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_areas_empresa_id_activo",
                table: "areas",
                columns: new[] { "empresa_id", "activo" });

            migrationBuilder.CreateIndex(
                name: "IX_areas_idarea_nisira_empresa_id",
                table: "areas",
                columns: new[] { "idarea_nisira", "empresa_id" });

            migrationBuilder.CreateIndex(
                name: "IX_cargos_empresa_id",
                table: "cargos",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_cargos_name",
                table: "cargos",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_cargos_reporta_a",
                table: "cargos",
                column: "reporta_a");

            migrationBuilder.CreateIndex(
                name: "IX_cargos_tipo_de_puesto_id",
                table: "cargos",
                column: "tipo_de_puesto_id");

            migrationBuilder.CreateIndex(
                name: "IX_empresas_activo",
                table: "empresas",
                column: "activo");

            migrationBuilder.CreateIndex(
                name: "IX_empresas_ruc",
                table: "empresas",
                column: "ruc");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_areas_area_id",
                table: "inspeccion_areas",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_areas_inspeccion_id",
                table: "inspeccion_areas",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_areas_local_id",
                table: "inspeccion_areas",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_inspectores_inspeccion_id",
                table: "inspeccion_inspectores",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_inspectores_local_id",
                table: "inspeccion_inspectores",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_inspectores_personal_id",
                table: "inspeccion_inspectores",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_responsables_area_area_id",
                table: "inspeccion_responsables_area",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_responsables_area_inspeccion_id",
                table: "inspeccion_responsables_area",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_responsables_area_local_id",
                table: "inspeccion_responsables_area",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inspeccion_responsables_area_personal_id",
                table: "inspeccion_responsables_area",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_area_id",
                table: "inspecciones",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_created_at",
                table: "inspecciones",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_empresa_id_area_id",
                table: "inspecciones",
                columns: new[] { "empresa_id", "area_id" });

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_fundo_id",
                table: "inspecciones",
                column: "fundo_id");

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_local_id",
                table: "inspecciones",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_server_updated_at",
                table: "inspecciones",
                column: "server_updated_at");

            migrationBuilder.CreateIndex(
                name: "IX_inspecciones_user_id_synced",
                table: "inspecciones",
                columns: new[] { "user_id", "synced" });

            migrationBuilder.CreateIndex(
                name: "IX_nivel_jerarquicos_name",
                table: "nivel_jerarquicos",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_notification_logs_inspeccion_id",
                table: "notification_logs",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_notification_logs_personal_id",
                table: "notification_logs",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_permissions_name",
                table: "permissions",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_personal_area_id",
                table: "personal",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_cargo_id",
                table: "personal",
                column: "cargo_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_dni",
                table: "personal",
                column: "dni",
                unique: true,
                filter: "[dni] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_personal_empresa_id",
                table: "personal",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_name",
                table: "personal",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_personal_planilla_id",
                table: "personal",
                column: "planilla_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_reporta_a",
                table: "personal",
                column: "reporta_a");

            migrationBuilder.CreateIndex(
                name: "IX_personal_tipo_de_personal_id",
                table: "personal",
                column: "tipo_de_personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_tipo_de_trabajador_id",
                table: "personal",
                column: "tipo_de_trabajador_id");

            migrationBuilder.CreateIndex(
                name: "IX_personal_access_tokens_token",
                table: "personal_access_tokens",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_personal_access_tokens_tokenable_type_tokenable_id",
                table: "personal_access_tokens",
                columns: new[] { "tokenable_type", "tokenable_id" });

            migrationBuilder.CreateIndex(
                name: "IX_planillas_empresa_id",
                table: "planillas",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_push_notification_tokens_user_id_active",
                table: "push_notification_tokens",
                columns: new[] { "user_id", "active" });

            migrationBuilder.CreateIndex(
                name: "IX_push_notification_tokens_user_id_token_platform",
                table: "push_notification_tokens",
                columns: new[] { "user_id", "token", "platform" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_registros_campania_id",
                table: "registros",
                column: "campania_id");

            migrationBuilder.CreateIndex(
                name: "IX_registros_fundo_id",
                table: "registros",
                column: "fundo_id");

            migrationBuilder.CreateIndex(
                name: "IX_registros_local_id",
                table: "registros",
                column: "local_id",
                unique: true,
                filter: "[local_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_registros_synced",
                table: "registros",
                column: "synced");

            migrationBuilder.CreateIndex(
                name: "IX_registros_user_id_fecha_registro",
                table: "registros",
                columns: new[] { "user_id", "fecha_registro" });

            migrationBuilder.CreateIndex(
                name: "IX_responsable_registro_inspeccion_id",
                table: "responsable_registro",
                column: "inspeccion_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_responsable_registro_local_id",
                table: "responsable_registro",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_responsable_registro_personal_id",
                table: "responsable_registro",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_local_id",
                table: "resultado_responsables",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_personal_id",
                table: "resultado_responsables",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_resultado_id",
                table: "resultado_responsables",
                column: "resultado_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_levantamiento_local_id",
                table: "resultado_responsables_levantamiento",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_levantamiento_personal_id",
                table: "resultado_responsables_levantamiento",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultado_responsables_levantamiento_resultado_id_personal_id",
                table: "resultado_responsables_levantamiento",
                columns: new[] { "resultado_id", "personal_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultado_visores_local_id",
                table: "resultado_visores",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultado_visores_personal_id",
                table: "resultado_visores",
                column: "personal_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultado_visores_resultado_id_personal_id",
                table: "resultado_visores",
                columns: new[] { "resultado_id", "personal_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_foto_final_aprobador_id",
                table: "resultados_inspeccion",
                column: "foto_final_aprobador_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_foto_inicial_aprobador_id",
                table: "resultados_inspeccion",
                column: "foto_inicial_aprobador_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_inspeccion_id",
                table: "resultados_inspeccion",
                column: "inspeccion_id");

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_local_id",
                table: "resultados_inspeccion",
                column: "local_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resultados_inspeccion_responsable_id",
                table: "resultados_inspeccion",
                column: "responsable_id");

            migrationBuilder.CreateIndex(
                name: "IX_role_permission_permission_id",
                table: "role_permission",
                column: "permission_id");

            migrationBuilder.CreateIndex(
                name: "IX_roles_name",
                table: "roles",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tipo_de_personal_empresa_id",
                table: "tipo_de_personal",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_tipo_de_puestos_name",
                table: "tipo_de_puestos",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_tipo_de_puestos_nivel_jerarquico_id",
                table: "tipo_de_puestos",
                column: "nivel_jerarquico_id");

            migrationBuilder.CreateIndex(
                name: "IX_tipo_de_trabajador_empresa_id",
                table: "tipo_de_trabajador",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_user_role_role_id",
                table: "user_role",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_microsoft_id",
                table: "users",
                column: "microsoft_id",
                unique: true,
                filter: "[microsoft_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_users_personal_id",
                table: "users",
                column: "personal_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "api_tokens");

            migrationBuilder.DropTable(
                name: "inspeccion_areas");

            migrationBuilder.DropTable(
                name: "inspeccion_inspectores");

            migrationBuilder.DropTable(
                name: "inspeccion_responsables_area");

            migrationBuilder.DropTable(
                name: "nivel_jerarquicos");

            migrationBuilder.DropTable(
                name: "notification_logs");

            migrationBuilder.DropTable(
                name: "personal_access_tokens");

            migrationBuilder.DropTable(
                name: "push_notification_tokens");

            migrationBuilder.DropTable(
                name: "registros");

            migrationBuilder.DropTable(
                name: "responsable_registro");

            migrationBuilder.DropTable(
                name: "resultado_responsables");

            migrationBuilder.DropTable(
                name: "resultado_responsables_levantamiento");

            migrationBuilder.DropTable(
                name: "resultado_visores");

            migrationBuilder.DropTable(
                name: "role_permission");

            migrationBuilder.DropTable(
                name: "tipo_de_puestos");

            migrationBuilder.DropTable(
                name: "user_role");

            migrationBuilder.DropTable(
                name: "campanias");

            migrationBuilder.DropTable(
                name: "fundos");

            migrationBuilder.DropTable(
                name: "resultados_inspeccion");

            migrationBuilder.DropTable(
                name: "permissions");

            migrationBuilder.DropTable(
                name: "roles");

            migrationBuilder.DropTable(
                name: "inspecciones");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "personal");

            migrationBuilder.DropTable(
                name: "areas");

            migrationBuilder.DropTable(
                name: "cargos");

            migrationBuilder.DropTable(
                name: "planillas");

            migrationBuilder.DropTable(
                name: "tipo_de_personal");

            migrationBuilder.DropTable(
                name: "tipo_de_trabajador");

            migrationBuilder.DropTable(
                name: "empresas");
        }
    }
}
