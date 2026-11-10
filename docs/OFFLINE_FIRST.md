# Funcionamiento sin conexión

La app guarda primero en el dispositivo y sincroniza con el servidor cuando hay red. Un inspector puede crear y editar inspecciones sin conexión, sin perder datos.

## Datos locales

Los datos viven en IndexedDB, en la base `inspeccionessst_db`, gestionada con Dexie en `frontend/src/app/services/database.service.ts`.

| Grupo | Tablas |
|---|---|
| Inspecciones | `inspecciones`, `inspeccion_areas`, `inspeccion_inspectores`, `inspeccion_responsables_area`, `resultados_inspeccion` y las relaciones de cada resultado |
| Catálogos | `empresas`, `fundos` (sedes), `areas`, `cargos`, `campanias`, `personal` y otros |
| Heredadas | `registros`, del sistema anterior |

Para inspeccionarlos en Chrome: `F12` → Application → IndexedDB → `inspeccionessst_db`.

Cada inspección tiene un `local_id` generado en el dispositivo. Ese identificador permite reconocerla en el servidor y evita duplicados. Con `synced: false` queda pendiente de envío.

Cerrar sesión no borra las inspecciones pendientes.

## Servicios

| Servicio | Responsabilidad |
|---|---|
| `DatabaseService` | Esquema y acceso a IndexedDB |
| `StorageService` | Operaciones locales de más alto nivel |
| `SyncService` | Envío, descarga y estado de la sincronización |
| `NetworkService` | Estado de la conexión |
| `ImageService` | Reducción de fotos |

## Cuándo se sincroniza

- Automáticamente cada 5 minutos, según `sync.autoSyncInterval` en `environment.ts`.
- Al recuperar la conexión.
- Manualmente, desde la app.

La pantalla de inicio escucha `syncStatus$` y actualiza los contadores al terminar cada sincronización.

## Envío de inspecciones

`SyncService.syncInspecciones()` envía **una inspección por petición**. Así, una inspección con problemas no bloquea a las demás y ninguna petición acumula las fotos de todas.

Antes de enviar cada inspección:

1. Arma los datos con sus relaciones y resultados.
2. Reduce las fotos que siguen sin optimizar: máximo 1600 px y JPEG con calidad 0.75. Si la imagen ya es liviana o falla la reducción, conserva la original.
3. Guarda la versión reducida en local, para no repetir el trabajo.

Una inspección marcada como eliminada no se reenvía: se pide su borrado en el servidor.

### Qué pasa si falla

| Situación | Resultado |
|---|---|
| Sin conexión o tiempo agotado | Se detiene. Las inspecciones siguen pendientes y sin error |
| 401, sesión vencida | Se detiene y la app pide iniciar sesión. Los datos se conservan |
| 429, límite de peticiones | Se detiene y reintenta en la siguiente sincronización |
| 413, fotos demasiado grandes | Sigue con las demás y marca el error en esa inspección |
| Rechazo del servidor, como falta de permisos | Sigue con las demás y marca el error en esa inspección |

El error se guarda en `sync_error` y se muestra en la lista de inspecciones. Se limpia al sincronizar con éxito, y nunca se envía al servidor.

## Descarga

La descarga trae inspecciones de `GET /sync/inspecciones`, página por página, y catálogos de `GET /sync/catalogos`.

La descarga de inspecciones es incremental: la app envía `ultima_sincronizacion` y recibe solo lo que cambió. Se apoya en dos reglas:

- **Marca propia:** el filtro usa `server_updated_at`, que cambia con la inspección, sus resultados y sus relaciones. `updated_at` no sirve para esto, porque no cambia al aprobar una foto ni al modificar relaciones. Se conserva para detectar conflictos.
- **Cursor del servidor:** la app guarda el `timestamp` de la respuesta, tomado antes de consultar, en `inspecciones_descarga`. El cursor solo avanza si la descarga termina bien, y el servidor repite 5 minutos para no perder transacciones que confirmaron tarde.

La descarga es completa al iniciar sesión, si no hay inspecciones locales, ante un conflicto, una vez al día y al pulsar **Sincronizar** en la lista de inspecciones. Así se cubren casos que un cursor no detecta, como un cambio de rol que da acceso a inspecciones antiguas.

### Catálogos

Los catálogos no usan cursor, porque sus registros también desaparecen al desactivarse o cesar. Se usa una huella por catálogo:

1. El servidor calcula una huella del contenido de cada catálogo.
2. La app envía las huellas que tiene, guardadas en `catalogos_descarga`.
3. El servidor devuelve solo los catálogos que cambiaron, cada uno completo.

Se consultan una vez por hora, además de al iniciar sesión y al sincronizar a mano. Se ignoran las huellas una vez al día, en la sincronización manual y para cualquier tabla local vacía. Si una pantalla de mantenimiento reescribe un catálogo local, se borran las huellas y el siguiente ciclo lo restaura.

Una inspección local pendiente **no se sobrescribe** con la versión del servidor: primero tiene que subir.

Las inspecciones eliminadas se propagan entre dispositivos con `GET /sync/inspecciones/deleted`, que devuelve un registro de cada borrado. Llega a todos los usuarios, porque solo contiene identificadores y cualquier participante puede tener una copia local.

## Fotos

Las fotos pendientes de envío están en el dispositivo y se ven sin conexión.

Las que ya están en el servidor son privadas. La app las descarga desde `GET /fotos` con el token de la sesión y las guarda en memoria hasta cerrar sesión o la app. Por eso, una foto sincronizada que no se abrió en esa sesión necesita conexión para verse. Los datos de la inspección siguen disponibles sin red.

## Conflictos

Cada inspección tiene un número `version` que sube con cualquier cambio en el servidor. La app envía la versión sobre la que trabajó, y si no coincide con la actual, hay conflicto. No depende del reloj de cada dispositivo.

Cuando hay conflicto:

1. El servidor rechaza el envío con `conflict: true` y `server_version`.
2. La app conserva los cambios locales y marca la inspección con `sync_conflict`.
3. Avisa una sola vez y deja de reenviarla.
4. El usuario pulsa **Resolver** en la lista de inspecciones y elige:
   - **Conservar la mía:** adopta la versión del servidor y sube los cambios locales, que reemplazan a los del servidor.
   - **Usar la del servidor:** descarta los cambios locales.

La elección es por inspección completa. No hay una fusión campo por campo.

Las copias locales anteriores a `version` usan todavía la comparación de fechas, hasta que reciben la versión en una descarga.

## Límites conocidos

- Mis Inspecciones lee todo desde IndexedDB y dibuja 20 tarjetas por tanda al hacer scroll. No pagina en el servidor, para seguir funcionando sin conexión.
- La API admite 60 peticiones por minuto por usuario. Una sincronización muy grande puede cortarse con 429 y continuar después.
- IndexedDB puede vaciarse si el sistema se queda sin espacio o el usuario borra los datos del navegador.

## Cómo comprobarlo

1. En Chrome, abre `F12` → Network y marca **Offline**.
2. Crea una inspección y comprueba que aparece como pendiente.
3. Quita **Offline** y espera la sincronización.
4. Comprueba que aparece un `POST /sync/inspecciones` por inspección y que el contador baja a cero.

Las pruebas automáticas están en `tests/sync-inspecciones.test.cjs`.
