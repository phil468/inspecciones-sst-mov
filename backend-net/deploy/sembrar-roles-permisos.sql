-- Roles y permisos iniciales de Inspecciones SST (los mismos de la base de desarrollo).
-- Se ejecuta DESPUÉS del script de tablas, con una cuenta administradora, sobre la base de la app.
-- Solo agrega lo que falta (busca por nombre): se puede ejecutar varias veces y nunca borra nada.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @permisos TABLE (name nvarchar(255), description nvarchar(255), resource nvarchar(255), action nvarchar(255));
INSERT INTO @permisos (name, description, resource, action) VALUES
    (N'areas.create', N'areas.create', N'areas', N'create'),
    (N'areas.delete', N'areas.delete', N'areas', N'delete'),
    (N'areas.update', N'areas.update', N'areas', N'update'),
    (N'areas.view', N'Ver áreas', N'areas', N'view'),
    (N'campanias.create', N'Crear campañas', N'campanias', N'create'),
    (N'campanias.delete', N'Eliminar campañas', N'campanias', N'delete'),
    (N'campanias.update', N'Actualizar campañas', N'campanias', N'update'),
    (N'campanias.view', N'Ver campañas', N'campanias', N'view'),
    (N'cargos.create', N'cargos.create', N'cargos', N'create'),
    (N'cargos.delete', N'cargos.delete', N'cargos', N'delete'),
    (N'cargos.update', N'cargos.update', N'cargos', N'update'),
    (N'cargos.view', N'Ver cargos', N'cargos', N'view'),
    (N'empresas.create', N'empresas.create', N'empresas', N'create'),
    (N'empresas.delete', N'empresas.delete', N'empresas', N'delete'),
    (N'empresas.update', N'empresas.update', N'empresas', N'update'),
    (N'empresas.view', N'Ver empresas', N'empresas', N'view'),
    (N'fundos.create', N'Crear sedes', N'fundos', N'create'),
    (N'fundos.delete', N'Eliminar sedes', N'fundos', N'delete'),
    (N'fundos.update', N'Actualizar sedes', N'fundos', N'update'),
    (N'fundos.view', N'Ver sedes', N'fundos', N'view'),
    (N'inspecciones.create', N'Crear inspecciones', N'inspecciones', N'create'),
    (N'inspecciones.delete', N'Eliminar inspecciones', N'inspecciones', N'delete'),
    (N'inspecciones.manage', N'Gestionar inspecciones', N'inspecciones', N'manage'),
    (N'inspecciones.update', N'Editar inspecciones', N'inspecciones', N'update'),
    (N'inspecciones.view', N'Ver inspecciones', N'inspecciones', N'view'),
    (N'lotes.create', N'Crear lotes', N'lotes', N'create'),
    (N'lotes.delete', N'Eliminar lotes', N'lotes', N'delete'),
    (N'lotes.manage', N'Gestionar lotes', N'catalogos', N'manage'),
    (N'lotes.update', N'Actualizar lotes', N'lotes', N'update'),
    (N'lotes.view', N'Ver lotes', N'lotes', N'view'),
    (N'materiales.create', N'Crear materiales', N'materiales', N'create'),
    (N'materiales.delete', N'Eliminar materiales', N'materiales', N'delete'),
    (N'materiales.manage', N'Gestionar materiales', N'catalogos', N'manage'),
    (N'materiales.update', N'Actualizar materiales', N'materiales', N'update'),
    (N'materiales.view', N'Ver materiales', N'materiales', N'view'),
    (N'mis-inspecciones.view', N'Ver mis inspecciones', N'mis-inspecciones', N'view'),
    (N'motivos.create', N'Crear motivos', N'motivos', N'create'),
    (N'motivos.delete', N'Eliminar motivos', N'motivos', N'delete'),
    (N'motivos.manage', N'Gestionar motivos', N'catalogos', N'manage'),
    (N'motivos.update', N'Actualizar motivos', N'motivos', N'update'),
    (N'motivos.view', N'Ver motivos', N'motivos', N'view'),
    (N'personal.create', N'personal.create', N'personal', N'create'),
    (N'personal.delete', N'personal.delete', N'personal', N'delete'),
    (N'personal.sync', N'Sincronizar personal desde API', N'personal', N'sync'),
    (N'personal.update', N'personal.update', N'personal', N'update'),
    (N'personal.view', N'Ver personal', N'personal', N'view'),
    (N'registros.create', N'Crear registros', N'registros', N'create'),
    (N'registros.delete', N'Eliminar registros', N'registros', N'delete'),
    (N'registros.read', N'Ver registros', N'registros', N'read'),
    (N'registros.update', N'Editar registros', N'registros', N'update'),
    (N'registros.view', N'Ver registros de calibración', N'registros', N'view'),
    (N'roles.create', N'Crear roles', N'roles', N'create'),
    (N'roles.delete', N'Eliminar roles', N'roles', N'delete'),
    (N'roles.update', N'Actualizar roles', N'roles', N'update'),
    (N'roles.view', N'Ver roles', N'admin', N'view'),
    (N'sync.execute', N'Ejecutar sincronización', N'sync', N'execute'),
    (N'users.create', N'Crear usuarios', N'users', N'create'),
    (N'users.delete', N'Eliminar usuarios', N'users', N'delete'),
    (N'users.update', N'Actualizar usuarios', N'users', N'update'),
    (N'users.view', N'Ver usuarios', N'users', N'view');


INSERT INTO permissions (name, description, resource, action, created_at, updated_at)
SELECT p.name, p.description, p.resource, p.action, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM @permisos p
WHERE NOT EXISTS (SELECT 1 FROM permissions x WHERE x.name = p.name);

DECLARE @roles TABLE (name nvarchar(255), description nvarchar(255));
INSERT INTO @roles (name, description) VALUES
    (N'Administrador', N'Acceso completo al sistema'),
    (N'Supervisor', N'Puede gestionar catálogos y ver todos los registros'),
    (N'Operador', N'Puede crear y ver sus propios registros'),
    (N'Personal', NULL);


INSERT INTO roles (name, description, created_at, updated_at)
SELECT r.name, r.description, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM @roles r
WHERE NOT EXISTS (SELECT 1 FROM roles x WHERE x.name = r.name);

DECLARE @asignados TABLE (rol nvarchar(255), permiso nvarchar(255));
INSERT INTO @asignados (rol, permiso) VALUES
    (N'Administrador', N'areas.create'),
    (N'Administrador', N'areas.delete'),
    (N'Administrador', N'areas.update'),
    (N'Administrador', N'areas.view'),
    (N'Administrador', N'campanias.create'),
    (N'Administrador', N'campanias.delete'),
    (N'Administrador', N'campanias.update'),
    (N'Administrador', N'campanias.view'),
    (N'Administrador', N'cargos.create'),
    (N'Administrador', N'cargos.delete'),
    (N'Administrador', N'cargos.update'),
    (N'Administrador', N'cargos.view'),
    (N'Administrador', N'empresas.create'),
    (N'Administrador', N'empresas.delete'),
    (N'Administrador', N'empresas.update'),
    (N'Administrador', N'empresas.view'),
    (N'Administrador', N'fundos.create'),
    (N'Administrador', N'fundos.delete'),
    (N'Administrador', N'fundos.update'),
    (N'Administrador', N'fundos.view'),
    (N'Administrador', N'inspecciones.create'),
    (N'Administrador', N'inspecciones.delete'),
    (N'Administrador', N'inspecciones.manage'),
    (N'Administrador', N'inspecciones.update'),
    (N'Administrador', N'inspecciones.view'),
    (N'Administrador', N'lotes.create'),
    (N'Administrador', N'lotes.delete'),
    (N'Administrador', N'lotes.manage'),
    (N'Administrador', N'lotes.update'),
    (N'Administrador', N'lotes.view'),
    (N'Administrador', N'materiales.create'),
    (N'Administrador', N'materiales.delete'),
    (N'Administrador', N'materiales.manage'),
    (N'Administrador', N'materiales.update'),
    (N'Administrador', N'materiales.view'),
    (N'Administrador', N'mis-inspecciones.view'),
    (N'Administrador', N'motivos.create'),
    (N'Administrador', N'motivos.delete'),
    (N'Administrador', N'motivos.manage'),
    (N'Administrador', N'motivos.update'),
    (N'Administrador', N'motivos.view'),
    (N'Administrador', N'personal.create'),
    (N'Administrador', N'personal.delete'),
    (N'Administrador', N'personal.sync'),
    (N'Administrador', N'personal.update'),
    (N'Administrador', N'personal.view'),
    (N'Administrador', N'registros.create'),
    (N'Administrador', N'registros.delete'),
    (N'Administrador', N'registros.read'),
    (N'Administrador', N'registros.update'),
    (N'Administrador', N'registros.view'),
    (N'Administrador', N'roles.create'),
    (N'Administrador', N'roles.delete'),
    (N'Administrador', N'roles.update'),
    (N'Administrador', N'roles.view'),
    (N'Administrador', N'sync.execute'),
    (N'Administrador', N'users.create'),
    (N'Administrador', N'users.delete'),
    (N'Administrador', N'users.update'),
    (N'Administrador', N'users.view'),
    (N'Supervisor', N'campanias.view'),
    (N'Supervisor', N'areas.view'),
    (N'Supervisor', N'empresas.view'),
    (N'Supervisor', N'inspecciones.create'),
    (N'Supervisor', N'inspecciones.update'),
    (N'Supervisor', N'inspecciones.view'),
    (N'Supervisor', N'personal.view'),
    (N'Supervisor', N'fundos.view'),
    (N'Supervisor', N'lotes.create'),
    (N'Supervisor', N'lotes.update'),
    (N'Supervisor', N'lotes.view'),
    (N'Supervisor', N'materiales.create'),
    (N'Supervisor', N'materiales.update'),
    (N'Supervisor', N'materiales.view'),
    (N'Supervisor', N'mis-inspecciones.view'),
    (N'Supervisor', N'motivos.create'),
    (N'Supervisor', N'motivos.update'),
    (N'Supervisor', N'motivos.view'),
    (N'Supervisor', N'registros.create'),
    (N'Supervisor', N'registros.delete'),
    (N'Supervisor', N'registros.update'),
    (N'Supervisor', N'registros.view'),
    (N'Supervisor', N'sync.execute'),
    (N'Operador', N'inspecciones.create'),
    (N'Operador', N'inspecciones.update'),
    (N'Operador', N'inspecciones.view'),
    (N'Operador', N'mis-inspecciones.view'),
    (N'Operador', N'registros.create'),
    (N'Operador', N'registros.read'),
    (N'Operador', N'registros.update'),
    (N'Operador', N'sync.execute'),
    (N'Personal', N'mis-inspecciones.view');


INSERT INTO role_permission (role_id, permission_id)
SELECT r.id, p.id
FROM @asignados a
JOIN roles r ON r.name = a.rol
JOIN permissions p ON p.name = a.permiso
WHERE NOT EXISTS (SELECT 1 FROM role_permission x WHERE x.role_id = r.id AND x.permission_id = p.id);

COMMIT TRANSACTION;

SELECT r.name AS rol, COUNT(rp.permission_id) AS permisos
FROM roles r LEFT JOIN role_permission rp ON rp.role_id = r.id
GROUP BY r.name ORDER BY r.name;
