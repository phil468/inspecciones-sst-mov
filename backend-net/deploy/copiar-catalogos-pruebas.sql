-- Entorno de pruebas: copia los catálogos de producción (MVT_SST) a la base de pruebas.
-- Ejecutar en SSMS, en el servidor .95, con una cuenta administradora y la base MVT_SST_PRUEBAS
-- seleccionada, DESPUÉS del script de tablas. Producción solo se lee: no se cambia nada en ella.
--
-- Copia: empresas, sedes (fundos), campañas, áreas, cargos y demás tablas de personal, el personal,
-- roles y permisos, insumos y botiquines. Con @CopiarUsuarios = 1 copia también los usuarios y sus
-- roles: cada uno entra a pruebas con su misma cuenta (Microsoft o contraseña).
-- NO copia inspecciones, hallazgos, registros, firmas, botiquines inspeccionados ni avisos.
--
-- Se puede repetir para refrescar los catálogos mientras pruebas no tenga datos propios: si ya hay
-- inspecciones, registros o datos de botiquines, se detiene sin cambiar nada.

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Origen sysname = N'MVT_SST';
DECLARE @CopiarUsuarios bit = 1;

IF DB_NAME() = @Origen OR DB_NAME() NOT LIKE N'%PRUEBAS%'
    THROW 50000, N'Selecciona la base de PRUEBAS (MVT_SST_PRUEBAS) antes de ejecutar este script.', 1;
IF OBJECT_ID(N'dbo.inspecciones') IS NULL
    THROW 50000, N'Faltan las tablas: ejecuta primero el script de tablas (esquema.sql) en esta base.', 1;
IF EXISTS (SELECT 1 FROM dbo.inspecciones) OR EXISTS (SELECT 1 FROM dbo.registros)
   OR EXISTS (SELECT 1 FROM dbo.botiquin_inspecciones) OR EXISTS (SELECT 1 FROM dbo.botiquin_usos)
   OR EXISTS (SELECT 1 FROM dbo.botiquin_habilitaciones) OR EXISTS (SELECT 1 FROM dbo.firmas_guardadas)
    THROW 50000, N'Pruebas ya tiene inspecciones, registros, firmas o datos de botiquines: no se copian catálogos encima.', 1;

DECLARE @tablas TABLE (orden int IDENTITY, nombre sysname);
INSERT @tablas (nombre) VALUES
    (N'empresas'), (N'fundos'), (N'campanias'), (N'areas'), (N'nivel_jerarquicos'), (N'tipo_de_puestos'),
    (N'cargos'), (N'planillas'), (N'tipo_de_personal'), (N'tipo_de_trabajador'), (N'personal'),
    (N'roles'), (N'permissions'), (N'role_permission'), (N'botiquin_insumos'), (N'botiquines');
IF @CopiarUsuarios = 1 INSERT @tablas (nombre) VALUES (N'users'), (N'user_role');

DECLARE @nombre sysname, @sql nvarchar(max), @columnas nvarchar(max), @identidad bit;

BEGIN TRANSACTION;

-- Llaves foráneas en pausa mientras se reemplazan los datos; al final se vuelven a comprobar todas.
DECLARE tablas CURSOR LOCAL FAST_FORWARD FOR SELECT QUOTENAME(name) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo');
OPEN tablas; FETCH NEXT FROM tablas INTO @nombre;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC (N'ALTER TABLE dbo.' + @nombre + N' NOCHECK CONSTRAINT ALL');
    FETCH NEXT FROM tablas INTO @nombre;
END
CLOSE tablas; DEALLOCATE tablas;

-- Sesiones de pruebas anteriores: dejan de valer si se reemplazan los usuarios.
IF @CopiarUsuarios = 1
BEGIN
    DELETE FROM dbo.api_tokens;
    DELETE FROM dbo.personal_access_tokens;
    DELETE FROM dbo.push_notification_tokens;
END

-- Se vacían en orden inverso y se copian en orden.
DECLARE borrar CURSOR LOCAL FAST_FORWARD FOR SELECT nombre FROM @tablas ORDER BY orden DESC;
OPEN borrar; FETCH NEXT FROM borrar INTO @nombre;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC (N'DELETE FROM dbo.' + @nombre);
    FETCH NEXT FROM borrar INTO @nombre;
END
CLOSE borrar; DEALLOCATE borrar;

DECLARE copiar CURSOR LOCAL FAST_FORWARD FOR SELECT nombre FROM @tablas ORDER BY orden;
OPEN copiar; FETCH NEXT FROM copiar INTO @nombre;
WHILE @@FETCH_STATUS = 0
BEGIN
    -- Solo las columnas que existen en las dos bases (y no son calculadas).
    SET @sql = N'SELECT @columnas = STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(d.name)), N'', '')
        FROM sys.columns d
        JOIN ' + QUOTENAME(@Origen) + N'.sys.columns o
          ON o.object_id = OBJECT_ID(N''' + QUOTENAME(@Origen) + N'.dbo.' + @nombre + N''') AND o.name COLLATE DATABASE_DEFAULT = d.name COLLATE DATABASE_DEFAULT
        WHERE d.object_id = OBJECT_ID(N''dbo.' + @nombre + N''') AND d.is_computed = 0 AND TYPE_NAME(d.system_type_id) <> N''timestamp''';
    EXEC sp_executesql @sql, N'@columnas nvarchar(max) OUTPUT', @columnas OUTPUT;
    SET @identidad = OBJECTPROPERTY(OBJECT_ID(N'dbo.' + @nombre), 'TableHasIdentity');

    SET @sql = CASE WHEN @identidad = 1 THEN N'SET IDENTITY_INSERT dbo.' + QUOTENAME(@nombre) + N' ON; ' ELSE N'' END
        + N'INSERT INTO dbo.' + QUOTENAME(@nombre) + N' (' + @columnas + N') SELECT ' + @columnas
        + N' FROM ' + QUOTENAME(@Origen) + N'.dbo.' + QUOTENAME(@nombre) + N';'
        + CASE WHEN @identidad = 1 THEN N' SET IDENTITY_INSERT dbo.' + QUOTENAME(@nombre) + N' OFF;' ELSE N'' END;
    EXEC (@sql);
    FETCH NEXT FROM copiar INTO @nombre;
END
CLOSE copiar; DEALLOCATE copiar;

-- Sin copiar usuarios, los de pruebas pueden apuntar a personal que ya no existe.
IF @CopiarUsuarios = 0
    UPDATE u SET personal_id = NULL FROM dbo.users u WHERE u.personal_id IS NOT NULL
        AND NOT EXISTS (SELECT 1 FROM dbo.personal p WHERE p.id = u.personal_id);

-- Se reactivan y se comprueban todas las llaves foráneas: si algo no cuadra, no se guarda nada.
DECLARE tablas2 CURSOR LOCAL FAST_FORWARD FOR SELECT QUOTENAME(name) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo');
OPEN tablas2; FETCH NEXT FROM tablas2 INTO @nombre;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC (N'ALTER TABLE dbo.' + @nombre + N' WITH CHECK CHECK CONSTRAINT ALL');
    FETCH NEXT FROM tablas2 INTO @nombre;
END
CLOSE tablas2; DEALLOCATE tablas2;

COMMIT TRANSACTION;

-- Resumen: filas en pruebas frente a producción (deben coincidir).
DECLARE @resumen TABLE (tabla sysname, pruebas int, produccion int);
DECLARE resumen CURSOR LOCAL FAST_FORWARD FOR SELECT nombre FROM @tablas ORDER BY orden;
OPEN resumen; FETCH NEXT FROM resumen INTO @nombre;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @sql = N'SELECT @t, (SELECT COUNT(*) FROM dbo.' + QUOTENAME(@nombre) + N'), (SELECT COUNT(*) FROM '
        + QUOTENAME(@Origen) + N'.dbo.' + QUOTENAME(@nombre) + N')';
    INSERT @resumen EXEC sp_executesql @sql, N'@t sysname', @nombre;
    FETCH NEXT FROM resumen INTO @nombre;
END
CLOSE resumen; DEALLOCATE resumen;
SELECT tabla, pruebas, produccion, CASE WHEN pruebas = produccion THEN 'OK' ELSE 'REVISAR' END AS estado FROM @resumen;
