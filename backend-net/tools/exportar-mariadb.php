<?php

/**
 * Genera un script T-SQL que copia los datos de MariaDB (backend Laravel) a SQL Server.
 *
 * Uso, desde la raíz del repositorio:
 *   php backend-net/tools/exportar-mariadb.php salida.sql
 *   sqlcmd -S "localhost\MSSQL2022" -E -d InspeccionesSST -I -f 65001 -b -i salida.sql
 *
 * - Lee la conexión de MariaDB del .env de Laravel; no la imprime.
 * - El script resultante vacía las tablas de destino y las vuelve a llenar, así que se puede
 *   repetir. Conserva los id, para que las referencias entre tablas sigan siendo válidas.
 * - Al terminar reactiva las claves foráneas con comprobación: si hay datos huérfanos, falla.
 * - No copia api_tokens (token de la API externa): se vuelve a pedir cuando haga falta.
 * - El archivo generado contiene datos personales: no se debe subir al repositorio.
 */

require __DIR__ . '/../../vendor/autoload.php';
$app = require __DIR__ . '/../../bootstrap/app.php';
$app->make(Illuminate\Contracts\Console\Kernel::class)->bootstrap();

use Illuminate\Support\Facades\DB;

$salida = $argv[1] ?? null;
if (!$salida) {
    fwrite(STDERR, "Uso: php exportar-mariadb.php salida.sql\n");
    exit(1);
}

// Orden de dependencias: primero las tablas referenciadas.
$tablas = [
    'empresas', 'fundos', 'campanias', 'nivel_jerarquicos', 'tipo_de_puestos', 'areas', 'cargos',
    'tipo_de_trabajador', 'tipo_de_personal', 'planillas', 'personal',
    'users', 'roles', 'permissions', 'user_role', 'role_permission',
    'personal_access_tokens', 'push_notification_tokens',
    'inspecciones', 'inspeccion_areas', 'inspeccion_inspectores', 'inspeccion_responsables_area',
    'responsable_registro', 'resultados_inspeccion', 'resultado_responsables',
    'resultado_responsables_levantamiento', 'resultado_visores',
    'notification_logs', 'registros',
];
$sinIdentidad = ['user_role', 'role_permission'];

$f = fopen($salida, 'w');
$w = fn (string $sql) => fwrite($f, $sql . "\n");

$w('SET NOCOUNT ON;');
$w('SET QUOTED_IDENTIFIER ON;'); // requerido por los índices filtrados (dni, microsoft_id)
$w('SET XACT_ABORT ON;');
$w("EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';");
foreach (array_reverse($tablas) as $t) {
    $w("DELETE FROM [$t];");
}
$w('GO');

$q = fn ($v) => $v === null ? 'NULL' : "N'" . str_replace("'", "''", (string) $v) . "'";
$resumen = [];

foreach ($tablas as $t) {
    $columnas = array_map(fn ($c) => $c->Field, DB::select("SHOW COLUMNS FROM `$t`"));
    $lista = implode(', ', array_map(fn ($c) => "[$c]", $columnas));
    $identidad = !in_array($t, $sinIdentidad, true);

    $total = 0;
    if ($identidad) $w("SET IDENTITY_INSERT [$t] ON;");

    // Se lee por bloques para no cargar en memoria las tablas con fotos.
    $orden = $identidad ? 'id' : implode(', ', array_slice($columnas, 0, 2));
    DB::table($t)->orderByRaw($orden)->chunk(200, function ($filas) use ($w, $q, $t, $lista, $columnas, &$total) {
        foreach ($filas as $fila) {
            $valores = implode(', ', array_map(fn ($c) => $q($fila->$c), $columnas));
            $w("INSERT INTO [$t] ($lista) VALUES ($valores);");
            $total++;
        }
        $w('GO');
    });

    if ($identidad) $w("SET IDENTITY_INSERT [$t] OFF;");
    $w('GO');
    $resumen[$t] = $total;
}

// Un solo modelo de permisos: quien tenía recurso.manage recibe recurso.create, recurso.update y
// recurso.delete, y el permiso .manage desaparece. En usuarios y roles, .manage también daba
// acceso a la lista, así que además recibe recurso.view; y usuarios.view pasa a ser users.view.
$w(<<<'SQL'
INSERT INTO permissions (name, description, resource, action, created_at, updated_at)
SELECT N'users.view', N'users.view', N'users', N'view', SYSUTCDATETIME(), SYSUTCDATETIME()
WHERE NOT EXISTS (SELECT 1 FROM permissions WHERE name = N'users.view');
INSERT INTO role_permission (role_id, permission_id)
SELECT DISTINCT rp.role_id, nuevo.id
FROM role_permission rp
JOIN permissions viejo ON viejo.id = rp.permission_id AND viejo.name = N'usuarios.view'
JOIN permissions nuevo ON nuevo.name = N'users.view'
WHERE NOT EXISTS (SELECT 1 FROM role_permission x WHERE x.role_id = rp.role_id AND x.permission_id = nuevo.id);
DELETE rp FROM role_permission rp JOIN permissions p ON p.id = rp.permission_id WHERE p.name = N'usuarios.view';
DELETE FROM permissions WHERE name = N'usuarios.view';
GO

DECLARE @recursos TABLE (recurso nvarchar(100), con_view bit);
INSERT INTO @recursos VALUES (N'empresas', 0), (N'areas', 0), (N'fundos', 0), (N'campanias', 0), (N'cargos', 0),
    (N'personal', 0), (N'users', 1), (N'roles', 1);
DECLARE @acciones TABLE (accion nvarchar(20), solo_con_view bit);
INSERT INTO @acciones VALUES (N'create', 0), (N'update', 0), (N'delete', 0), (N'view', 1);

INSERT INTO permissions (name, description, resource, action, created_at, updated_at)
SELECT r.recurso + N'.' + a.accion, r.recurso + N'.' + a.accion, r.recurso, a.accion, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM @recursos r CROSS JOIN @acciones a
WHERE (a.solo_con_view = 0 OR r.con_view = 1)
  AND NOT EXISTS (SELECT 1 FROM permissions p WHERE p.name = r.recurso + N'.' + a.accion);

INSERT INTO role_permission (role_id, permission_id)
SELECT DISTINCT rp.role_id, nuevo.id
FROM role_permission rp
JOIN permissions viejo ON viejo.id = rp.permission_id
JOIN @recursos r ON viejo.name = r.recurso + N'.manage'
CROSS JOIN @acciones a
JOIN permissions nuevo ON nuevo.name = r.recurso + N'.' + a.accion
WHERE (a.solo_con_view = 0 OR r.con_view = 1)
  AND NOT EXISTS (SELECT 1 FROM role_permission x WHERE x.role_id = rp.role_id AND x.permission_id = nuevo.id);

DELETE rp FROM role_permission rp
JOIN permissions p ON p.id = rp.permission_id
JOIN @recursos r ON p.name = r.recurso + N'.manage';
DELETE p FROM permissions p JOIN @recursos r ON p.name = r.recurso + N'.manage';
GO
SQL);

// Decisión del 2026-11-07: el Supervisor solo ve sedes (fundos) y campañas.
$w(<<<'SQL'
DELETE rp FROM role_permission rp
JOIN roles r ON r.id = rp.role_id
JOIN permissions p ON p.id = rp.permission_id
WHERE r.name = N'Supervisor'
  AND p.name IN (N'fundos.create', N'fundos.update', N'fundos.delete', N'fundos.manage',
                 N'campanias.create', N'campanias.update', N'campanias.delete', N'campanias.manage');
GO
SQL);

$w("EXEC sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';");
$w('GO');
fclose($f);

foreach ($resumen as $t => $n) {
    echo str_pad($t, 40) . $n . "\n";
}
