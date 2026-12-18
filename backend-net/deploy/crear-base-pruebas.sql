-- Entorno de pruebas (sstpruebas.movitecnica.pe): crea la base MVT_SST_PRUEBAS y su login.
-- Ejecutar en SSMS, en el servidor .95, con una cuenta administradora. Se puede repetir.
--
-- ANTES de ejecutar: cambia <CLAVE> por una clave nueva (no la de producción) y guárdala: deploy.ps1
-- la pide la primera vez que publica en pruebas. No puede contener ";".
--
-- Después:
--   1. Con la base MVT_SST_PRUEBAS seleccionada, ejecuta el script de tablas
--      (backend-net\publish\esquema.sql, lo genera: deploy.ps1 -ScriptBaseDatos).
--   2. Con la misma base seleccionada, ejecuta copiar-catalogos-pruebas.sql.

USE master;
GO

IF DB_ID(N'MVT_SST_PRUEBAS') IS NULL
BEGIN
    -- Misma intercalación que producción, para que las búsquedas se comporten igual.
    DECLARE @intercalacion sysname = CONVERT(sysname, DATABASEPROPERTYEX(N'MVT_SST', 'Collation'));
    EXEC (N'CREATE DATABASE [MVT_SST_PRUEBAS] COLLATE ' + @intercalacion);
    PRINT 'Base MVT_SST_PRUEBAS creada.';
END
ELSE PRINT 'La base MVT_SST_PRUEBAS ya existía.';
GO

ALTER DATABASE [MVT_SST_PRUEBAS] SET COMPATIBILITY_LEVEL = 150;
-- Pruebas no necesita copias del registro de transacciones.
ALTER DATABASE [MVT_SST_PRUEBAS] SET RECOVERY SIMPLE;
GO

IF SUSER_ID(N'MVT_SST_PRUEBAS_USER') IS NULL
BEGIN
        CREATE LOGIN [MVT_SST_PRUEBAS_USER] WITH PASSWORD = N'<CLAVE>', CHECK_POLICY = ON, DEFAULT_DATABASE = [MVT_SST_PRUEBAS];
    PRINT 'Login MVT_SST_PRUEBAS_USER creado.';
END
ELSE PRINT 'El login MVT_SST_PRUEBAS_USER ya existía (no se cambia su clave).';
GO

USE [MVT_SST_PRUEBAS];
GO

-- Igual que producción: solo leer y escribir datos (las tablas las crea el administrador).
IF USER_ID(N'MVT_SST_PRUEBAS_USER') IS NULL CREATE USER [MVT_SST_PRUEBAS_USER] FOR LOGIN [MVT_SST_PRUEBAS_USER];
ALTER ROLE db_datareader ADD MEMBER [MVT_SST_PRUEBAS_USER];
ALTER ROLE db_datawriter ADD MEMBER [MVT_SST_PRUEBAS_USER];
GO

SELECT DB_NAME() AS base, DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS intercalacion,
       (SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()) AS compatibilidad,
       IS_ROLEMEMBER('db_datawriter', 'MVT_SST_PRUEBAS_USER') AS usuario_puede_escribir;
