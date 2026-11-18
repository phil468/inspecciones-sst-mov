# Backend en C# (migración desde Laravel)

API de Inspecciones SST reescrita en **C# con ASP.NET Core MVC 9** y **Entity Framework Core 9**, sobre **SQL Server**. Reemplazará al backend Laravel de la raíz del repositorio. Mientras dure la migración, los dos conviven para comparar sus respuestas ruta por ruta.

## Decisiones

| Tema | Decisión |
|---|---|
| Versión | .NET 9 y EF Core 9.0.22, el estándar de la empresa. El soporte de .NET 9 termina el 10 de noviembre de 2026; pasar a .NET 10 LTS solo implica cambiar `TargetFramework` y los paquetes. |
| Estilo | Controladores MVC que devuelven JSON, sin vistas Razor. |
| Contrato | Mismas rutas `/api/v1/...` y JSON en `snake_case`, con fechas `2026-11-07T10:52:14.000000Z`, para que la app Ionic funcione sin cambios. |
| Base de datos | Mismos nombres de tablas y columnas que en MariaDB, para que la migración de datos sea directa. |
| Tokens | Se conserva el formato de Laravel Sanctum (`id|texto`, con SHA-256 en `personal_access_tokens`), para que las sesiones abiertas sigan valiendo. |
| Permisos | Un solo modelo `recurso.view/create/update/delete`, sin `.manage`. El Supervisor solo **ve** sedes y campañas. |

### Diferencias con el esquema de MariaDB

- **Borrado en cascada:** SQL Server no admite varias rutas de cascada ni autorreferencias con `SET NULL`. Solo se borra en cascada dentro de cada agregado: una inspección con sus hijos, un hallazgo con sus responsables y visores, y un usuario o rol con sus asignaciones. El resto de claves foráneas usa `NO ACTION`. Como casi todo usa borrado lógico, en la práctica no cambia nada.
- **ENUM:** se guardan como texto y se validan con restricciones `CHECK`.
- **Únicos en columnas que admiten NULL** (`dni`, `microsoft_id`): índice filtrado `IS NOT NULL`, que equivale al `UNIQUE` de MariaDB.
- **No se migran** las tablas internas de Laravel: `jobs`, `failed_jobs`, `migrations` y `password_reset_tokens`.

## Fases

1. **Proyecto y modelo de datos.** Hecho: entidades de las 30 tablas, migración inicial y `GET /api/health`.
2. **Autenticación y permisos.** En curso:
   - Hecho: `POST auth/login`, `GET auth/me`, `GET user`, `POST auth/logout`, `POST auth/logout-all` y `POST auth/check-permission`.
   - Hecho: contraseñas bcrypt de Laravel, límite de intentos y el filtro `[RequierePermiso]`.
   - Hecho: los tokens de usuarios desactivados dejan de valer.
   - Hecho, usuarios y roles: `usuarios` (lista, detalle, crear, editar, borrar, asignar y quitar rol), `roles` (lista, detalle, crear, editar y borrar) y `permisos`. Las rutas antiguas `users/...` no se migran: la app no las usa.
   - Permisos: ver pide `users.view` o `roles.view` (la lista de roles también se abre con `users.create` o `users.update`, para el formulario de usuarios); crear, editar y borrar piden `recurso.create`, `recurso.update` y `recurso.delete`. La copia desde MariaDB convierte `users.manage` y `roles.manage` en esos permisos más el de ver, y `usuarios.view` en `users.view`. La app ya revisa estos permisos en vez de `.manage`.
   - Comprobado contra Laravel con los mismos datos: las 17 respuestas de lectura son idénticas campo por campo, salvo las listas de permisos, que cambian por la conversión.
   - Corregido respecto a Laravel:
     - Nadie puede asignar un rol ni dar a un rol permisos que él no tiene, ni modificar o borrar a un usuario con más permisos que los suyos.
     - Nadie puede desactivarse, borrarse ni cambiarse los roles a sí mismo.
     - El rol Administrador conserva siempre todos sus permisos, y los roles que usa el código (Administrador, Supervisor, Operador y Personal) no se renombran ni se borran.
     - Cambiar la contraseña de un usuario o desactivarlo cierra sus sesiones abiertas.
     - Un usuario con inspecciones o registros no se borra (antes daba error 500), y un rol con usuarios asignados tampoco (antes los dejaba sin rol).
     - Quitar un rol lee el id de la ruta; antes lo esperaba en el cuerpo y siempre fallaba.
     - Las contraseñas nuevas se guardan con bcrypt de costo 12 y prefijo `$2y$`, que Laravel también acepta, y no pueden superar 72 bytes.
   - Preparado, sin credenciales todavía: login con Microsoft (`auth/microsoft`, `auth/microsoft/callback` y `auth/session`, mismas rutas y respuestas que Laravel). Mientras falten los datos de Azure responde 501. Ver "Inicio de sesión con Microsoft" más abajo.
   - Corregido respecto a Laravel en el login con Microsoft:
     - Se valida el `state`, con PKCE y `nonce`. Laravel no lo validaba, así que alguien podía hacer que otra persona quedara conectada con la cuenta de él.
     - Solo entran cuentas del tenant de la empresa. Laravel aceptaba cualquier cuenta de Microsoft y, al buscar por correo, podía quedarse con una cuenta existente.
     - Una cuenta ya vinculada a otra identidad de Microsoft no se vuelve a vincular.
     - `returnUrl` no acepta `//otro-sitio`.
     - Crear cuentas nuevas se puede apagar (`CrearUsuarios`) o limitar por dominio (`DominiosPermitidos`).
     - Límite de 20 solicitudes por minuto por IP.
     - La pantalla de login muestra por qué no se pudo entrar (usuario inactivo, cuenta sin acceso o error).
3. **Catálogos.** En curso:
   - Hecho: empresas, áreas, sedes, campañas y cargos (lista, detalle, crear, editar y borrar), y personal (lista paginada, detalle, crear, editar, borrar, marcar cesado, reactivar, `validar-notificacion` y `asegurar-acceso`).
   - Comprobado contra Laravel con los mismos datos: las 20 respuestas de lectura, incluido personal con relaciones, paginación y orden, son idénticas campo por campo.
   - Permisos: leer catálogos basta con iniciar sesión; crear, editar y borrar piden `recurso.create`, `recurso.update` y `recurso.delete`. La copia desde MariaDB convierte cada `recurso.manage` de estos seis catálogos en esos tres permisos y lo elimina.
   - Corregido respecto a Laravel:
     - La lista y el detalle de personal piden `personal.view`. Antes cualquier usuario autenticado descargaba el DNI, el correo y el celular de todo el personal.
     - `validar-notificacion` pide los mismos permisos que ver datos personales en el catálogo.
     - En `asegurar-acceso`, quien no tiene `personal.update` solo puede completar un correo vacío, no reemplazar uno registrado.
     - Personal solo guarda los campos conocidos, validados, y el orden de la lista acepta solo columnas conocidas.
     - Al marcar como inspector a alguien con rol Personal, su rol pasa a Operador. En Laravel ese paso fallaba en silencio.
     - Las claves foráneas deben apuntar a registros no borrados, los largos se validan contra la columna (antes daban error 500), una campaña editada no puede terminar antes de empezar, y un cargo o una persona no pueden reportarse a sí mismos.
   - Pendiente: la sincronización de personal con la API externa (`personal/sync-from-api` y `sync-status`).
4. **Inspecciones.** En curso:
   - Hecho: `GET inspecciones/{id}`, `GET fotos?path=` (privadas, 300 por minuto por usuario), la subida de la foto de levantamiento y la aprobación o rechazo de la foto inicial y final. También el historial de aprobaciones.
   - Comprobado contra Laravel con los mismos datos: el detalle de inspección es idéntico campo por campo y las fotos llegan con los mismos bytes.
   - Corregido respecto a Laravel:
     - El detalle usa la misma visibilidad que la lista. Antes, un usuario sin ficha veía inspecciones ajenas con hallazgos sin responsable.
     - Un inspector sin cargo también puede aprobar.
     - Una foto ya aprobada no se vuelve a aprobar (cambiaba la fecha de cierre).
     - El historial y la respuesta de aprobación ya no incluyen el DNI ni los datos de contacto del aprobador.
   - Hecho, los avisos: `POST inspecciones/{local_id}/notificar`, `POST notificaciones/masivas` y el aviso automático al validar una foto final. Mismo correo que Laravel (asunto, diseño y textos) y las mismas reglas de a quién avisar.
   - Cola de correos: los correos quedan en `notification_logs` y un servicio en segundo plano los envía por SMTP (MailKit), separados 5 segundos por destinatario y con hasta 3 intentos (reintentos a los 30 s y 2 min). Si la API se reinicia, no se pierde ninguno, y con varias instancias ninguno sale dos veces. Los registros copiados de Laravel nunca se reenvían.
   - Push: `push-notifications/register`, `deactivate`, `tokens` y `test`. El envío queda **sin configurar**: Laravel usaba la API antigua de FCM, que Google apagó en 2024, y la app aún no tiene proyecto de Firebase. Cada intento queda en `notification_logs` como error, igual que en Laravel sin `FCM_SERVER_KEY`.
   - Corregido respecto a Laravel en los avisos:
     - Los envíos manuales tienen límite: 10 por minuto por usuario.
     - El texto del correo se escapa, y el resumen de la respuesta ya no incluye el correo de cada destinatario.
     - Un dispositivo queda activo solo para el último usuario que lo registra; antes el anterior seguía recibiendo los avisos.
     - El correo de una inspección borrada antes del envío se omite, y un correo sin destinatario no se reintenta.
   - Hecho, la plantilla Excel: `GET inspecciones/{local_id}/template`, con ClosedXML (licencia MIT) sobre `Recursos/sig-fr-056.xlsx`, el formato SIG-FR-056 v5 de Movitecnica (responsables con su firma en la cabecera, sede con su N° de trabajadores, una fila por hallazgo con su área, fotos inicial y final, nivel de riesgo con color y comentarios). Límite: 30 descargas por minuto por usuario.
   - Corregido respecto a Laravel en la plantilla:
     - Un texto que empieza con `=` se guarda como texto. Antes se volvía fórmula y Excel la ejecutaba al abrir el archivo.
     - El domicilio y la actividad económica van en sus celdas visibles. Antes iban a celdas ocultas, y el Excel mostraba los datos de ejemplo de la plantilla.
     - Un inspector sin cargo también aparece en las firmas, y el RUC queda como texto.
   - No se migran la lista, crear, editar y borrar por id (`GET/POST/PUT/DELETE inspecciones`): la app no las usa, porque todo cambio pasa por la sincronización.
5. **Sincronización offline.** En curso:
   - Hecho, la descarga: `GET sync/catalogos` (solo envía los catálogos que cambiaron), `sync/inspecciones` (incremental y paginada), `sync/inspecciones/show/{local_id}`, `sync/inspecciones/deleted`, `sync/registros` y `sync/status`.
   - Comprobado: con los mismos datos y usuarios, sus respuestas son idénticas campo por campo a las de Laravel.
   - Diferencias intencionales con Laravel: `show` aplica la misma visibilidad que la lista (antes negaba algunas inspecciones visibles), y un inspector sin cargo ya no desaparece de la respuesta.
   - Hecho, registros (módulo heredado): `GET registros` (la app lo pide justo después de iniciar sesión; sin él, el login fallaba), `POST registros` y `GET registros/estadisticas`. Cada usuario solo ve y crea los suyos; un `local_id` de otro usuario responde 409 (Laravel devolvía el registro ajeno). No se migran `show`, `update` ni `destroy` por id: la app no los usa.
   - Hecho, la subida: `POST sync/inspecciones` (con conflictos por versión, o por fecha si el dispositivo aún no tiene versión), `sync/inspecciones/delete` y `sync/registros`.
   - Fotos: se guardan en `Storage:FotosRoot`, una carpeta privada; en desarrollo es la misma de Laravel. Solo se aceptan JPEG, PNG o WebP de hasta 10 MB, comprobando el contenido del archivo.
   - Corregido respecto a Laravel:
     - Solo se modifica una inspección que el usuario puede ver.
     - Un hallazgo de otra inspección se rechaza; antes se movía de inspección.
     - Una ruta de foto en texto solo se acepta si ya era la de ese hallazgo.
     - El personal, las áreas y los responsables se validan antes de guardar.
     - Un registro de otro usuario no se puede sobrescribir.
     - El catálogo de personal solo incluye DNI y correo para quien tiene `inspecciones.create`, `inspecciones.update`, `personal.create` o `personal.update`.
   - Se mantiene como en Laravel: una inspección borrada que vuelve a llegar desde un dispositivo se restaura, y el formulario puede marcar un hallazgo como "Ejecutado" sin pasar por la aprobación de la foto (decidido: se deja así, el inspector puede subir la foto inicial y la final).
   - Reglas de planificación por rol (nuevas, solo en C#; la app las aplica en el formulario y el servidor al sincronizar):
     - Administrador: inspecciones planeadas o no planeadas; la planeada exige al menos un inspector y la vigencia.
     - Supervisor: planeadas o no planeadas, siempre con vigencia; elige los inspectores.
     - Cualquier otro rol (inspector u Operador): solo no planeadas, sin vigencia, y queda él mismo como único inspector (su usuario debe estar vinculado a una ficha de personal). En una inspección existente firma, pero no cambia el tipo, la vigencia ni los inspectores.
   - Avisos en tiempo real (SignalR, `/hubs/avisos`): cuando cambian inspecciones, las apps abiertas sincronizan solo los cambios al instante; cuando a un usuario le cambian la contraseña, los roles o el estado, sus apps comprueban la sesión y, si ya no vale, vuelven al login. El aviso no lleva datos: cada app los pide por las rutas normales, que aplican permisos y visibilidad. El token va en la URL solo en esa ruta (el navegador no permite cabeceras en un WebSocket). Si el canal falla, queda la sincronización periódica.
   - `personal/sync-from-api` y `personal/sync-status` responden 501 con un mensaje claro hasta que se migre la sincronización con la API externa de personal.
6. **Migración de datos** de MariaDB a SQL Server, y pruebas comparando ambos backends.
7. **Cambio:** apuntar la app al backend nuevo y retirar Laravel.

Cada fase incluye pruebas automáticas. Los problemas conocidos del backend actual se corrigen al reescribir cada módulo, en vez de copiarlos.

## Uso en desarrollo

Requisitos: SDK de .NET 9 y SQL Server, en local con la instancia `localhost\MSSQL2022` y autenticación de Windows.

```bash
cd backend-net
dotnet tool restore                                    # instala dotnet-ef 9.0.22
dotnet tool run dotnet-ef database update -p src/Insst.Api
dotnet run --project src/Insst.Api                     # http://localhost:8001
```

- `GET http://localhost:8001/api/health` comprueba la API y la base.
- `GET http://localhost:8001/openapi/v1.json` devuelve la especificación OpenAPI (solo en desarrollo).

La cadena de conexión local está en `appsettings.Development.json` y no lleva contraseña. En otros entornos se configura con la variable `ConnectionStrings__Default`; nunca se guarda en el repositorio.

### Correo

El servidor SMTP está en la sección `Correo` (en desarrollo, el sandbox de Mailtrap, que no entrega a nadie). El usuario y la clave van en *user-secrets* o en variables de entorno, nunca en `appsettings`:

```bash
dotnet user-secrets set "Correo:Usuario" "..." --project src/Insst.Api
dotnet user-secrets set "Correo:Clave" "..." --project src/Insst.Api
# en producción: Correo__Host, Correo__Puerto, Correo__Usuario, Correo__Clave, Correo__RemitenteCorreo
```

Sin `Correo:Host`, la API funciona igual y los correos esperan en la cola hasta que se configure. `Notificaciones:FrontendUrl` es la dirección del botón "Ver inspección".

### Inicio de sesión con Microsoft

Está en la sección `Microsoft`. Para activarlo hace falta registrar la app en Microsoft Entra ID (Azure) como **cuenta de un solo tenant** y cargar sus datos:

1. En el registro de la app, agregar como URI de redirección (plataforma *Web*) la ruta `.../api/v1/auth/microsoft/callback` de cada entorno; en desarrollo, `http://localhost:8001/api/v1/auth/microsoft/callback`.
2. Crear un secreto de cliente y guardar los datos (el secreto nunca en `appsettings`):

```bash
dotnet user-secrets set "Microsoft:TenantId" "<id del directorio (GUID)>" --project src/Insst.Api
dotnet user-secrets set "Microsoft:ClientId" "<id de la aplicación>" --project src/Insst.Api
dotnet user-secrets set "Microsoft:ClientSecret" "..." --project src/Insst.Api
# en producción: Microsoft__TenantId, Microsoft__ClientId, Microsoft__ClientSecret, Microsoft__RedirectUri, Microsoft__FrontendUrl
```

- `TenantId` debe ser el GUID del directorio de la empresa: con `common`, `organizations` o `consumers` el servicio no se activa.
- `FrontendUrl` es la app a la que se vuelve después de entrar; en desarrollo, la del puerto 8101.
- `CrearUsuarios` (por defecto `true`, como Laravel) crea con el rol Personal la cuenta de quien entra por primera vez. `DominiosPermitidos` (por ejemplo `["vanguardfresh.pe"]`) limita qué correos pueden crear cuenta.
- El `state` y la clave de sesión viven en la caché en memoria: con varias instancias de la API, cambiarla por `AddDistributedSqlServerCache`.
- Permisos de Microsoft que pide: `openid profile email` (no necesita Microsoft Graph).

### Copiar los datos de MariaDB

Con MariaDB en marcha, desde la raíz del repositorio:

```bash
php backend-net/tools/exportar-mariadb.php C:/temp/importar.sql
sqlcmd -S "localhost\MSSQL2022" -E -d InspeccionesSST -I -f 65001 -b -i C:\temp\importar.sql
```

Vacía las tablas de SQL Server y las vuelve a llenar conservando los id, así que se puede repetir. Al final verifica todas las claves foráneas y quita al Supervisor los permisos de crear y editar sedes y campañas. **El `.sql` generado contiene datos personales:** guárdalo fuera del repositorio y bórralo después.

### Probar la app contra este backend

```bash
cd frontend
npx ng serve --configuration csharp     # http://localhost:8101 → API en localhost:8001
```

Usa otro puerto que la app normal (8100, contra Laravel), así que su almacenamiento local va por separado y no se mezclan los datos de prueba. Por ahora funcionan el inicio de sesión con correo y contraseña, la sincronización completa (descargar, subir, borrar y resolver conflictos), las fotos, la aprobación de evidencias, el envío de notificaciones, la descarga del Excel, el mantenimiento de catálogos y personal, y las pantallas de usuarios y roles. Fallará la sincronización de personal con la API externa hasta migrar su ruta.

### Pruebas automáticas

```bash
dotnet test
```

Usan su propia base, `InspeccionesSST_Test`, que borran y vuelven a crear en cada ejecución. Nunca tocan la base de desarrollo. Con otro servidor, define `INSST_TEST_CONNECTION`.

Para cambiar el modelo:

```bash
dotnet tool run dotnet-ef migrations add NombreDelCambio -p src/Insst.Api -o Data/Migrations
```

## Despliegue en el servidor

La API y la app Ionic se publican juntas: la API sirve la app compilada desde `wwwroot`, en la misma dirección (`https://sst.movitecnica.pe/`), así que no hace falta CORS. Las rutas de la app (`/personal`, `/inspecciones/...`) devuelven `index.html`; las que empiezan por `api/` u `hubs/` nunca.

**Modo IIS (el que se usa):** la app es el sitio de IIS `app_sst_sig`, como los demás sistemas del servidor, con el módulo de ASP.NET Core que ya tiene IIS (`AspNetCoreModuleV2`, el mismo que usan las otras apps .NET). Se publica con su propio .NET incluido (*self-contained*): no depende de lo que haya instalado en el servidor, y los parches de .NET se aplican volviendo a publicar, sin tocar IIS. Prepararla no instala nada en IIS ni lo reinicia.

| Pieza | Dónde |
|---|---|
| Servidor | 192.168.200.71 (Windows Server 2022), sitio IIS `app_sst_sig`, grupo de aplicaciones `app_sst_sig` (sin código administrado, siempre encendido) |
| App | `C:\inetpub\wwwroot\app_sst_sig` (desde el equipo de desarrollo: `\\192.168.200.71\wwwroot\app_sst_sig`). El sitio apunta a esta carpeta, **no** a `wwwroot`: la app sirve ella misma la pantalla. Todas las peticiones las atiende la app, así que IIS no entrega archivos de la carpeta |
| Direcciones | `http://192.168.200.71:8006/` (red interna), `http://sst.movitecnica.pe` (redirige a https) y `https://sst.movitecnica.pe` (SNI) |
| Base de datos | SQL Server 2019 en 192.168.200.95, base `MVT_SST`, usuario `MVT_SST_USER` (solo lectura y escritura) |
| Directorio de personal | Vista `dbo.vw_personal_directorio` en GNRLMOVITECNICA (192.168.200.31), login `SST_DIRECTORIO_LECTOR` de solo lectura |
| Fotos | `C:\apps\sst_datos\fotos` |
| Claves | `appsettings.Production.json`, que solo existe en el servidor (nunca en el repositorio) y solo leen la app y los administradores |
| Errores | Visor de eventos → Aplicación, orígenes `IIS AspNetCore Module V2` e `Insst.Api` |

**SQL Server 2019:** la API usa el nivel de compatibilidad 150 (`Database:CompatibilityLevel`), para que EF no genere funciones de versiones posteriores, y las pruebas corren con su base en ese nivel. Con un servidor más nuevo se puede subir el valor.

### Primera vez

1. **Base de datos** (SSMS en el .95, con una cuenta administradora). La intercalación debe ser `Modern_Spanish_CI_AI` y el servidor debe aceptar autenticación de SQL Server:

   ```sql
   CREATE DATABASE MVT_SST COLLATE Modern_Spanish_CI_AI;
   CREATE LOGIN MVT_SST_USER WITH PASSWORD = N'<clave>', DEFAULT_DATABASE = MVT_SST, CHECK_POLICY = ON, CHECK_EXPIRATION = OFF;
   USE MVT_SST;
   CREATE USER MVT_SST_USER FOR LOGIN MVT_SST_USER;
   ALTER ROLE db_datareader ADD MEMBER MVT_SST_USER;
   ALTER ROLE db_datawriter ADD MEMBER MVT_SST_USER;
   ```

2. **Tablas, roles y permisos.** En el equipo de desarrollo, `.\backend-net\deploy\deploy.ps1 -ScriptBaseDatos` genera `backend-net/publish/esquema.sql`. En SSMS, sobre `MVT_SST` y con la cuenta administradora, ejecutar ese script y después `backend-net/deploy/sembrar-roles-permisos.sql`. Los dos se pueden repetir sin problema.

3. **Publicar** (equipo de desarrollo), conectado al servidor con una cuenta administradora:

   ```powershell
   net use \\192.168.200.71\wwwroot /user:WIN-FJJF9F4BEUV\Administrador
   net use \\192.168.200.71\IPC$ /user:WIN-FJJF9F4BEUV\Administrador
   .\backend-net\deploy\deploy.ps1
   ```

   Copia la app y, la primera vez, pregunta los datos de la base (la clave se escribe oculta) para crear `appsettings.Production.json` en el servidor. El modelo está en `deploy/appsettings.Production.ejemplo.json`. Si la app venía como servicio (`InsstSst`), lo detiene y lo deshabilita.

4. **Sitio de IIS** (en el servidor, PowerShell como administrador). El script viaja con la app:

   ```powershell
   cd C:\inetpub\wwwroot\app_sst_sig
   powershell -ExecutionPolicy Bypass -File .\configurar-iis.ps1
   ```

   Comprueba que IIS tenga `AspNetCoreModuleV2` (si no, se detiene sin cambiar nada); libera lo que usaba el servicio y recupera su certificado; deja la configuración sin HTTP.sys; ajusta el grupo de aplicaciones (sin código administrado, siempre encendido, sin reciclajes programados); apunta el sitio a la carpeta de la app con sus enlaces (8006 interno, 80 y 443 del dominio con SNI) y el certificado; da permisos y comprueba `/api/health`. Solo toca este sitio. Con `-HuellaCertificado <huella>` usa otro certificado.

5. **Primer administrador** (en el servidor, dentro de `C:\inetpub\wwwroot\app_sst_sig`). Pide la clave sin mostrarla (mínimo 12 caracteres):

   ```powershell
   cd C:\inetpub\wwwroot\app_sst_sig
   .\Insst.Api.exe crear-admin --email admin@movitecnica.pe --nombre "Administrador"
   ```

   Con `--restablecer` cambia la clave de una cuenta existente, la activa y le da el rol Administrador (sirve para recuperar el acceso).

### Cada versión nueva

```powershell
.\backend-net\deploy\deploy.ps1                 # pruebas, compilación, copia y comprobación
.\backend-net\deploy\deploy.ps1 -SinPruebas     # más rápido, si ya se probó
.\backend-net\deploy\deploy.ps1 -SoloPreparar   # solo arma backend-net/publish/app_sst_sig
```

El script pone `app_offline.htm` (IIS detiene solo esta app y muestra "se está actualizando"), deja el servidor igual que el paquete (sin tocar `appsettings.Production.json` ni `logs`), escribe `version.txt` con el commit publicado, quita `app_offline.htm` y comprueba `/api/health`. Los demás sitios no se enteran. Si la carpeta tiene archivos que no son de esta app, se detiene en lugar de borrarlos.

Si hay migraciones nuevas, **antes** de publicar: `deploy.ps1 -ScriptBaseDatos` y ejecutar el script en SSMS con la cuenta administradora (el usuario de la app no puede cambiar tablas).

### HTTPS

La cámara del navegador, la app instalable, la copia del directorio sin conexión y el inicio de sesión con Microsoft necesitan HTTPS. El certificado de Let's Encrypt de `sst.movitecnica.pe` va en el enlace https del sitio `app_sst_sig`, como en los demás sitios, y win-acme lo puede renovar con su instalación normal en IIS. `http://sst.movitecnica.pe` redirige a https (`DominioHttps`); la IP interna sigue por http.

### Correos por Microsoft 365 (Graph), login con Microsoft y monitoreo

**Registro de la app en Entra ID** (lo hace el administrador de Azure). Puede ser uno solo para las dos cosas o uno para cada una (mejor separados: quien obtenga la clave del login no podría enviar correos).

| Para | Permiso o ajuste en el registro |
|---|---|
| Enviar correos | Permiso **de aplicación** `Mail.Send` de Microsoft Graph, con **consentimiento de administrador**. Recomendado: una *Application Access Policy* en Exchange Online que limite la app al buzón `no-reply-ssomac@movitecnica.pe` (sin ella, la app puede enviar como cualquier persona) |
| Login con Microsoft | Plataforma **Web** con la dirección de redirección `https://sst.movitecnica.pe/api/v1/auth/microsoft/callback` (y `http://localhost:8001/api/v1/auth/microsoft/callback` para probar en local). Permisos delegados `openid`, `profile`, `email` |

**Configuración** en `appsettings.Production.json` del servidor (modelo en [deploy/appsettings.Production.ejemplo.json](deploy/appsettings.Production.ejemplo.json)); en local, con `dotnet user-secrets set "Correo:Graph:ClientSecret" "..."`, etc. El secreto nunca va en el repositorio.

- `Correo:Graph`: `TenantId`, `ClientId`, `ClientSecret`, `Remitente` y `SecretoVenceEl` (fecha que muestra Azure al crear el secreto, `AAAA-MM-DD`). Con `Graph` completo se envía por Graph; si no, por SMTP (`Correo:Host`).
- `Microsoft`: `TenantId`, `ClientId`, `ClientSecret`, `SecretoVenceEl`, `RedirectUri`, `FrontendUrl` y `DominiosPermitidos` (`["movitecnica.pe"]`: solo esas cuentas reciben usuario al entrar por primera vez, con el rol Personal; `CrearUsuarios: false` lo desactiva).
- Después de cambiar la configuración, reciclar el grupo de aplicaciones `app_sst_sig`.

**Comprobar:** en la app, Inicio → panel **Salud del sistema** (solo administradores) → **Correo de prueba**, que llega al correo de quien lo pide.

**Monitoreo de salud** (`Salud`): cada 12 horas la API revisa los secretos de Microsoft (si el secreto sigue siendo válido, si la app tiene `Mail.Send` y cuántos días faltan para `SecretoVenceEl`), el directorio del .31 y la cola de correos. Avisa desde 30 días antes (`DiasAviso`).

- Los problemas se ven en el panel **Salud del sistema** del Inicio y en `GET /api/v1/salud` (permiso `roles.update` o `users.update`).
- Se avisa por correo, como máximo una vez al día por problema, a `Salud:Destinatarios` o, si está vacío, a los administradores activos.
- Todo queda también en el visor de eventos del servidor (origen `Insst.Api`). Si lo que falla es el envío de correos, el aviso solo puede verse en el panel y en el visor.
- **Cuando venza un secreto:** pedir uno nuevo al administrador de Azure, ponerlo con su nueva `SecretoVenceEl` y reciclar el grupo de aplicaciones.

### Directorio de personal (base general del .31)

Búsqueda de personal por DNI o nombre (`GET /api/v1/directorio/personal?q=`) y paquete para usar sin conexión (`/api/v1/directorio/personal/paquete`, con versión: solo se descarga si cambió). Lo usan quienes tienen `personal.view/create/update` o `inspecciones.create/update`. En el dispositivo la copia se guarda cifrada (AES-GCM, clave no exportable) y se borra al cerrar sesión; sin HTTPS no se guarda copia.

1. En el .31, con una cuenta administradora: [deploy/directorio-personal-31.sql](deploy/directorio-personal-31.sql) (vista con solo los campos necesarios, sin la contraseña, y login de solo lectura sobre la vista). Revisar antes su paso 0.
2. En `appsettings.Production.json` del servidor:

   ```json
   "Directorio": {
     "Conexion": "Server=192.168.200.31;Database=GNRLMOVITECNICA;User Id=SST_DIRECTORIO_LECTOR;Password=<clave>;Encrypt=True;TrustServerCertificate=True"
   }
   ```

   Opcionales: `MinutosEnMemoria` (10), `MinutosEntreCesados` (60; 0 lo desactiva). Sin `Conexion`, la búsqueda responde 503 y el formulario se llena a mano.

Cada hora, quien figure como cesado en los últimos 5 días y ya exista en la app (por documento) queda marcado como cesado. Nunca se crea personal automáticamente.

### Si algo falla

- **Error 500.30 o la app no arranca:** Visor de eventos → Registros de Windows → Aplicación (origen `IIS AspNetCore Module V2`). Para ver más: `stdoutLogEnabled="true"` en `web.config` y revisar la carpeta `logs` (volver a `false` después).
- **El sitio no inicia:** otro sitio usa los mismos enlaces (`appcmd list site`).
- **Probar el paquete en local:** dentro de `backend-net/publish/app_sst_sig`, `.\Insst.Api.exe` con `ConnectionStrings__Default` y `Urls=http://localhost:8098/`.

### Alternativa: servicio de Windows (HTTP.sys)

Si IIS no tuviera el módulo de ASP.NET Core (instalarlo reinicia IIS), la app puede correr como servicio de Windows con HTTP.sys, que comparte los puertos 80/443 con IIS por nombre de dominio: `deploy.ps1 -Modo Servicio`, que pone un `web.config` ([deploy/web.servicio.config](deploy/web.servicio.config)) para que IIS no entregue archivos de la carpeta, y en el servidor `instalar-servicio.ps1` (con `-SoloCertificado -HuellaCertificado <huella>` para el certificado y cada renovación).

**Volver al modo servicio desde IIS:** en el servidor, detener el sitio `app_sst_sig` y quitarle los enlaces de `sst.movitecnica.pe`; `Set-Service InsstSst -StartupType Automatic`; publicar con `deploy.ps1 -Modo Servicio`; ejecutar `instalar-servicio.ps1 -HuellaCertificado <huella>`.

## Estructura

```
backend-net/
├── Insst.sln
├── .config/dotnet-tools.json   herramienta dotnet-ef fijada
├── src/Insst.Api/
│   ├── Auth/                   tokens compatibles con Sanctum, permisos y límite de login
│   ├── Controllers/            controladores MVC (JSON)
│   ├── Data/AppDbContext.cs    mapeo EF Core y convenciones
│   ├── Data/Migrations/        migraciones de SQL Server
│   ├── Dtos/                   forma del JSON de respuesta
│   ├── Models/                 entidades (catálogos, seguridad, inspecciones)
│   ├── Recursos/               logo del correo y plantilla Excel
│   ├── Services/Notificaciones/  correo, cola de envío, plantilla y push
│   └── Serialization/          formato de fechas igual al de Laravel
├── tests/Insst.Api.Tests/      pruebas de integración (xUnit)
├── deploy/                     despliegue: deploy.ps1, instalar-servicio.ps1, configurar-iis.ps1, roles y permisos
└── tools/exportar-mariadb.php  copia de datos desde MariaDB
```
