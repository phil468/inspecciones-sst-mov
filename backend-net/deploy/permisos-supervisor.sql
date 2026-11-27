-- Permisos de inspecciones para el rol Supervisor (noviembre de 2026).
-- La siembra inicial no se los daba: el Supervisor no veía «Inspecciones» ni podía crearlas,
-- aunque el servidor ya tenía sus reglas (crea planeadas o no planeadas, con vigencia, y elige
-- los inspectores). Solo agrega lo que falta; se puede ejecutar varias veces. No da permiso de borrar.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

INSERT INTO role_permission (role_id, permission_id)
SELECT r.id, p.id
FROM roles r
JOIN permissions p ON p.name IN (N'inspecciones.view', N'inspecciones.create', N'inspecciones.update',
                                 N'empresas.view', N'areas.view', N'personal.view')
WHERE r.name = N'Supervisor'
  AND NOT EXISTS (SELECT 1 FROM role_permission x WHERE x.role_id = r.id AND x.permission_id = p.id);

COMMIT TRANSACTION;

SELECT p.name AS permiso_del_supervisor
FROM roles r JOIN role_permission rp ON rp.role_id = r.id JOIN permissions p ON p.id = rp.permission_id
WHERE r.name = N'Supervisor' ORDER BY p.name;
