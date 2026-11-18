/*
  Directorio de personal para Inspecciones SST (y, más adelante, otros sistemas).
  Se ejecuta en el servidor 192.168.200.31, en SSMS, con una cuenta administradora.
  Se puede ejecutar varias veces: crea lo que falta y actualiza la vista.

  Qué hace:
    1. Vista dbo.vw_personal_directorio en GNRLMOVITECNICA: solo las columnas que la app necesita
       (nunca U_MVT_PASSWORD), el personal VIGENTE y los cesados de los últimos 5 días (la app
       solo los usa para marcar como cesado a quien ya tenía registrado).
    2. Login SST_DIRECTORIO_LECTOR con permiso SOLO de lectura sobre esa vista. No puede leer la
       tabla [@MVT_EMPPLA] ni nada más de la base.

  ANTES DE EJECUTAR:
    - Cambia <CLAVE_SEGURA> (más abajo) por una clave larga. No la guardes en este archivo ni en el
      repositorio: va solo en appsettings.Production.json del servidor de la app (ver README).
    - El DNI está en [Code] y U_MVT_FECHA_CESE es datetime (confirmado el 2026-11-18).
*/

USE [GNRLMOVITECNICA];
GO

-- 0. Comprobaciones (solo consulta, no cambia nada) -------------------------------------------
-- Muestra: [Code] es el DNI.
SELECT TOP 5 [Code], [Name], [U_MVT_ESTADO], [U_MVT_FECHA_CESE] FROM dbo.[@MVT_EMPPLA];
-- Tipos de las columnas usadas.
SELECT c.name, t.name AS tipo FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.[@MVT_EMPPLA]') AND c.name IN (N'Code', N'Name', N'U_MVT_FECHA_CESE');
-- Valores de estado existentes.
SELECT [U_MVT_ESTADO], COUNT(*) AS cantidad FROM dbo.[@MVT_EMPPLA] GROUP BY [U_MVT_ESTADO];
GO

-- 1. Vista -------------------------------------------------------------------------------------
IF OBJECT_ID(N'dbo.vw_personal_directorio', N'V') IS NULL
    EXEC (N'CREATE VIEW dbo.vw_personal_directorio AS SELECT 1 AS pendiente');
GO

ALTER VIEW dbo.vw_personal_directorio
AS
SELECT
    CAST(e.[Name] AS nvarchar(50))                          AS codigo,
    LTRIM(RTRIM(CAST(e.[Code] AS nvarchar(30))))            AS documento,
    LTRIM(RTRIM(e.[U_MVT_APPAT]))                           AS apellido_paterno,
    LTRIM(RTRIM(e.[U_MVT_APMAT]))                           AS apellido_materno,
    LTRIM(RTRIM(REPLACE(CONCAT(e.[U_MVT_NOM1], N' ', e.[U_MVT_NOM2], N' ', e.[U_MVT_NOM3]), N'  ', N' '))) AS nombres,
    e.[U_MVT_PUESTO]                                        AS puesto,
    e.[U_MVT_SEDE]                                          AS sede,
    e.[U_MVT_AREA]                                          AS area,
    e.[U_MVT_ESTADO]                                        AS estado,
    e.[U_MVT_CORREO]                                        AS correo,
    e.[U_MVT_CORREOPERSONAL]                                AS correo_personal,
    CAST(e.[U_MVT_FECHA_CESE] AS date)                      AS fecha_cese
FROM dbo.[@MVT_EMPPLA] AS e
WHERE e.[U_MVT_ESTADO] = N'VIGENTE'
   OR e.[U_MVT_FECHA_CESE] >= DATEADD(day, -5, CAST(GETDATE() AS date));
GO

-- 2. Login y usuario de solo lectura -------------------------------------------------------------
USE [master];
GO
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'SST_DIRECTORIO_LECTOR')
    CREATE LOGIN [SST_DIRECTORIO_LECTOR]
        WITH PASSWORD = N'<CLAVE_SEGURA>', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF,
             DEFAULT_DATABASE = [GNRLMOVITECNICA];
GO

USE [GNRLMOVITECNICA];
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'SST_DIRECTORIO_LECTOR')
    CREATE USER [SST_DIRECTORIO_LECTOR] FOR LOGIN [SST_DIRECTORIO_LECTOR];
GO
-- Solo la vista. La vista y la tabla son de dbo, así que no hace falta permiso sobre la tabla.
GRANT SELECT ON dbo.vw_personal_directorio TO [SST_DIRECTORIO_LECTOR];
GO

-- 3. Verificación ------------------------------------------------------------------------------
EXECUTE AS USER = N'SST_DIRECTORIO_LECTOR';
    SELECT estado, COUNT(*) AS cantidad FROM dbo.vw_personal_directorio GROUP BY estado;  -- debe funcionar
    BEGIN TRY
        SELECT TOP 1 1 FROM dbo.[@MVT_EMPPLA];                                             -- debe fallar
        PRINT N'ATENCIÓN: el usuario puede leer la tabla [@MVT_EMPPLA]. Revisa los permisos del rol public.';
    END TRY
    BEGIN CATCH
        PRINT N'Bien: el usuario NO puede leer la tabla [@MVT_EMPPLA], solo la vista.';
    END CATCH
REVERT;
GO
