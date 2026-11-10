# Documento técnico: Inspecciones SST

| | |
|---|---|
| **Versión** | 1.1 |
| **Última actualización** | 6 de noviembre de 2026 |
| **Audiencia** | Desarrolladores y responsables técnicos |
| **Rama principal** | `main-mov` |

Este documento explica cómo está construido el sistema y por qué. Para instalarlo, usarlo o consultar cada ruta, sigue los enlaces de la sección [Documentos relacionados](#documentos-relacionados).

> **Cómo mantenerlo:** actualiza este documento en el mismo cambio que modifica el comportamiento que describe, y agrega una línea al [historial](#historial-de-cambios).

## Contenido

1. [Qué es el sistema](#1-qué-es-el-sistema)
2. [Arquitectura](#2-arquitectura)
3. [Estructura del código](#3-estructura-del-código)
4. [Modelo de datos](#4-modelo-de-datos)
5. [Flujo de una inspección](#5-flujo-de-una-inspección)
6. [Sincronización](#6-sincronización)
7. [Fotos](#7-fotos)
8. [Seguridad](#8-seguridad)
9. [Notificaciones](#9-notificaciones)
10. [Pruebas](#10-pruebas)
11. [Decisiones de diseño](#11-decisiones-de-diseño)
12. [Límites conocidos y pendientes](#12-límites-conocidos-y-pendientes)
13. [Migración a C#](#13-migración-a-c)

## 1. Qué es el sistema

Inspecciones SST permite registrar inspecciones de seguridad y salud en el trabajo y dar seguimiento a sus hallazgos hasta cerrarlos, incluso en lugares sin conexión.

| Característica | Cómo se resuelve |
|---|---|
| Trabajo en campo sin red | La app guarda en IndexedDB y sincroniza después |
| Seguimiento de hallazgos | Roles por resultado y validación de fotos |
| Varias personas sobre la misma inspección | Detección de conflictos por versión |
| Control de acceso | Roles y permisos, en la API y en la interfaz |
| Evidencia privada | Fotos fuera de `public/`, servidas con autenticación |
| Web y Android | Una sola app Ionic con Capacitor |

## 2. Arquitectura

```mermaid
flowchart LR
    subgraph Dispositivo
        UI[App Ionic / Angular]
        IDB[(IndexedDB)]
        UI <--> IDB
    end

    subgraph Servidor
        API[API Laravel]
        DB[(MySQL / MariaDB)]
        FOTOS[(storage/app/fotos)]
        COLA[Cola de correos]
        API <--> DB
        API <--> FOTOS
        API --> COLA
    end

    UI <-->|HTTPS + token Sanctum| API
    COLA --> SMTP[Servidor de correo]
    API <--> MS[Microsoft OAuth]
    API --> RRHH[API externa de personal]
```

| Capa | Tecnología |
|---|---|
| Interfaz | Angular 20 (componentes standalone), Ionic 8 |
| Móvil | Capacitor 7, Android |
| Datos locales | IndexedDB con Dexie 4, base `inspeccionessst_db` |
| API | PHP 8.1+, Laravel 10, Sanctum, Socialite |
| Base de datos | MySQL o MariaDB |
| Excel | PhpSpreadsheet, sobre la plantilla `public/inspecciones_internas.xlsx` |

## 3. Estructura del código

```text
app/
  Console/Commands/     Comandos: usuarios, personal, duplicados y fotos
  Helpers/ImageHelper   Validación y guardado de imágenes
  Http/Controllers/Api  Controladores de la API
  Http/Middleware       CheckPermission
  Jobs/                 Envío de correos
  Models/               Modelos Eloquent
  Services/             Notificaciones, push y sincronización de personal
config/                 Incluye cors.php, sanctum.php y filesystems.php
database/               Migraciones y seeders
routes/api.php          Rutas de la API, versión v1
tests/                  PHPUnit y pruebas de Node
frontend/
  android/              Proyecto nativo
  src/app/
    components/         Componentes compartidos
    interceptors/       Token y manejo de sesión vencida
    models/             Tipos del dominio
    pages/              Pantallas
    pipes/              Incluye fotoPrivada
    services/           Sincronización, datos locales, API y fotos
  src/theme/            Tema y tokens de marca
docs/                   Documentación
```

Servicios principales del frontend:

| Servicio | Responsabilidad |
|---|---|
| `SyncService` | Envío, descarga, conflictos y estado de sincronización |
| `DatabaseService` | Esquema y consultas de IndexedDB |
| `StorageService` | Operaciones locales de más alto nivel |
| `ApiService` | Cliente HTTP y formato de errores |
| `AuthService` | Sesión y permisos |
| `FotoService` | Descarga autenticada de fotos |
| `ImageService` | Reducción de fotos |
| `NetworkService` | Estado de la conexión |

## 4. Modelo de datos

```mermaid
erDiagram
    EMPRESAS ||--o{ AREAS : tiene
    EMPRESAS ||--o{ INSPECCIONES : recibe
    FUNDOS ||--o{ INSPECCIONES : ubica
    USERS ||--o{ INSPECCIONES : crea
    PERSONAL |o--o| USERS : "se vincula a"
    INSPECCIONES ||--o{ INSPECCION_AREAS : cubre
    INSPECCIONES ||--o{ INSPECCION_INSPECTORES : "asigna a"
    INSPECCIONES ||--o{ RESULTADOS_INSPECCION : contiene
    PERSONAL ||--o{ INSPECCION_INSPECTORES : participa
    PERSONAL ||--o{ RESULTADOS_INSPECCION : "es responsable"
    RESULTADOS_INSPECCION ||--o{ RESULTADO_VISORES : "lo ven"
    RESULTADOS_INSPECCION ||--o{ RESULTADO_RESPONSABLES_LEVANTAMIENTO : "lo levantan"
    USERS }o--o{ ROLES : tiene
    ROLES }o--o{ PERMISSIONS : agrupa
```

Campos que conviene conocer en `inspecciones`:

| Campo | Uso |
|---|---|
| `local_id` | UUID generado en el dispositivo. Identifica la inspección en todos lados y evita duplicados |
| `version` | Sube con cualquier cambio. Detecta conflictos |
| `server_updated_at` | Marca para la descarga incremental |
| `updated_at` | Fecha de Eloquent. No cambia con los resultados ni las relaciones |
| `deleted_at` | Borrado lógico, que se propaga a otros dispositivos |

Campos solo locales, que nunca se envían al servidor: `sync_error` y `sync_conflict`. El campo `id` local tampoco se envía; la referencia al servidor es `server_id`.

En la interfaz, los *fundos* se llaman **sedes**. El código, las tablas y los permisos conservan `fundos`.

## 5. Flujo de una inspección

Esta sección describe el proceso completo: quién hace cada paso, qué ocurre en el sistema y a quién se avisa. Refleja el comportamiento actual. Lo que el proceso aún no cubre está en [Brechas del flujo](#brechas-del-flujo).

### Actores

| Actor | Quién es | Qué hace |
|---|---|---|
| **Creador** | Usuario con `inspecciones.create`: Operador, Supervisor o Administrador | Registra la inspección, la sincroniza y envía el primer aviso |
| **Inspector** | Personal marcado como inspector y asignado a la inspección | Firma la inspección y valida las fotos de levantamiento |
| **Responsable** | Persona indicada en `responsable_id`, una por hallazgo | Queda a cargo del hallazgo y recibe los correos |
| **Responsable de levantamiento** | Una o más personas por hallazgo | Corrige el problema y sube la foto final |
| **Visor** | Una o más personas por hallazgo | Consulta el hallazgo y recibe los correos |
| **Administrador** | Usuario con ese rol | La API le permite actuar como inspector o responsable de levantamiento |
| **App** | Ionic, con IndexedDB | Guarda en el dispositivo y sincroniza |
| **API** | Laravel | Valida, guarda y decide a quién notificar |
| **Cola de correos** | `SendInspeccionNotificationEmailJob` | Envía los correos y registra el resultado |

Una misma persona puede tener varios papeles. Inspector, responsable, responsable de levantamiento y visor dependen de cada inspección. Son distintos de los roles de acceso (`Administrador`, `Supervisor`, `Operador` y `Personal`), descritos en [PERMISOS.md](PERMISOS.md).

### Vista general

```mermaid
flowchart TD
    subgraph CR[Creador]
        A1[Crea la inspección y asigna inspectores]
        A2[Registra hallazgos y asigna personas]
        A3[Guarda en el dispositivo]
        A4[Pulsa la campana]
    end
    subgraph IN[Inspector]
        I1[Firma la inspección]
        I2{Revisa la foto final}
    end
    subgraph SI[App y API]
        S1[Sincroniza con el servidor]
        S2[Correo: Resultados Pendientes]
        S3[Guarda la foto para revisión]
        S4[Marca Ejecutado y guarda la fecha de cierre]
        S5[Guarda el rechazo y su comentario]
        S6[Correo a las personas del hallazgo]
    end
    subgraph RL[Levantamiento]
        R1[Corrige el problema en campo]
        R2[Sube la foto final]
    end

    A1 --> I1 --> A2 --> A3 --> S1 --> A4 --> S2 --> R1 --> R2 --> S3 --> I2
    I2 -->|Aprueba| S4 --> S6
    I2 -->|Rechaza| S5 --> S6
    S5 -->|Debe corregir| R1
```

Las etapas 1 a 3 funcionan sin conexión hasta el momento de sincronizar. Las etapas 4 a 8 necesitan conexión.

### Etapa 1: crear la inspección

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 1.1 | Creador | Abre **Inspecciones** y crea una nueva | Prepara el formulario con los catálogos locales |
| 1.2 | Creador | Completa empresa, sede, tipo, áreas, número de registro y fecha | Valida los campos obligatorios |
| 1.3 | Creador | Selecciona a los inspectores | Muestra solo el personal marcado como inspector |
| 1.4 | App | Comprueba correo y cuenta de cada persona elegida, si hay conexión | Si falta algo, pide el correo y crea un usuario con rol `Personal` |
| 1.5 | Inspector | Firma en su recuadro | Guarda `firma_digital` y `fecha_firma` en la relación con la inspección |

### Etapa 2: registrar los hallazgos

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 2.1 | Creador | Agrega el hallazgo, su descripción y nivel de riesgo | Genera un `local_id` para el resultado |
| 2.2 | Creador | Toma la foto inicial | `ImageService` la reduce a 1600 px como máximo |
| 2.3 | Creador | Indica la acción a tomar y el estado | Calcula la fecha de cierre (ver la tabla siguiente) |
| 2.4 | Creador | Asigna responsable, visores y responsables de levantamiento | Repite la comprobación del paso 1.4, sobre todo el personal |

| Estado inicial | Significado | `fecha_cierre` |
|---|---|---|
| `Pendiente` | Requiere corrección | Fecha límite según el riesgo: Alto 2 días, Medio 7 y Bajo 15 |
| `Cumplimiento` | Cumple; no requiere levantamiento | Fecha de la inspección, editable |
| `Buena Práctica` | Práctica destacada; no requiere levantamiento | Fecha de la inspección, editable |
| `Ejecutado` | Se corrigió durante la inspección | Fecha de la inspección |

### Etapa 3: guardar y sincronizar

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 3.1 | Creador | Guarda la inspección | La deja en IndexedDB como pendiente de envío |
| 3.2 | App | Envía la inspección | `POST /sync/inspecciones`, en el ciclo de 5 minutos, al recuperar la conexión o con **Sincronizar** |
| 3.3 | API | Comprueba permisos y `version` | Exige `inspecciones.create` o `inspecciones.update`. Si la versión no coincide, hay [conflicto](#conflictos) |
| 3.4 | API | Guarda los datos | Crea o actualiza la inspección, sus relaciones y sus fotos. Sube `version` y `server_updated_at` |
| 3.5 | App de los demás usuarios | Descarga los cambios | La inspección aparece en **Mis Inspecciones** de quienes participan |

Sincronizar **no envía correos**. Las personas asignadas solo ven la inspección si abren la app.

### Etapa 4: avisar a las personas asignadas

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 4.1 | Creador o inspector | Pulsa la **campana** y confirma | La app exige conexión y que la inspección esté sincronizada |
| 4.2 | API | Recibe `POST /inspecciones/{local_id}/notificar` | Solo acepta al creador, a un inspector de la inspección o a un Administrador |
| 4.3 | API | Agrupa los hallazgos por persona | Cada persona recibe un solo correo, con sus hallazgos y sus papeles |
| 4.4 | API | Aplica las [reglas de envío](#reglas-de-envío) | Crea un registro en `notification_logs` y encola el correo |
| 4.5 | Cola de correos | Envía el correo | Actualiza el registro a `sent` o `error` |

### Etapa 5: corregir y subir la evidencia

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 5.1 | Responsable de levantamiento | Abre el enlace del correo o **Mis Inspecciones** | Muestra los hallazgos en los que participa |
| 5.2 | Responsable de levantamiento | Corrige el problema en campo | Sin acción en el sistema |
| 5.3 | Responsable de levantamiento | Sube la foto final, de la cámara o la galería | `POST /resultados/{id}/foto-final`. Necesita conexión; no queda en cola |
| 5.4 | API | Valida el permiso, el estado y la imagen | Guarda la foto, deja `foto_final_estado` en `pendiente` y borra el comentario anterior |

Subir la foto **no avisa al inspector**, y es [intencional](#11-decisiones-de-diseño): un correo por cada foto saturaría su bandeja. La ve cuando abre la inspección.

### Etapa 6: validar la evidencia

| Paso | Actor | Actividad | Qué hace el sistema |
|---|---|---|---|
| 6.1 | Inspector | Abre la inspección en **Mis Inspecciones** o en el formulario | Muestra **Aprobar** y **Rechazar** si la foto está en `pendiente` |
| 6.2 | Inspector | Aprueba | `foto_final_estado` pasa a `aprobada`, `estado` a `Ejecutado` y `fecha_cierre` a la fecha real. Guarda quién aprobó y cuándo |
| 6.3 | Inspector | O rechaza. **Mis Inspecciones** pide el motivo, que es opcional; el formulario no lo pide | `foto_final_estado` pasa a `rechazada` y `estado` sigue en `Pendiente`. El flujo vuelve al paso 5.2 |
| 6.4 | API | Notifica automáticamente | Envía correo a responsable, responsables de levantamiento y visores **de ese hallazgo**, según las [reglas de envío](#reglas-de-envío). Si el aviso falla, la validación se conserva |
| 6.5 | App | Recarga la inspección | La guarda en IndexedDB con `syncInspeccionFromServer` |

No hay límite de rechazos. Si el inspector escribió un motivo, el correo lo incluye.

```mermaid
sequenceDiagram
    actor RL as Responsable de levantamiento
    actor IN as Inspector
    participant API
    participant Cola as Cola de correos
    actor P as Personas del hallazgo

    RL->>API: POST /resultados/{id}/foto-final
    API-->>RL: foto_final_estado = pendiente
    Note over API,IN: No se avisa al inspector
    IN->>API: POST /resultados/{id}/foto-final/validar
    alt Aprueba
        API->>API: estado = Ejecutado, fecha_cierre = ahora
    else Rechaza
        API->>API: foto_final_estado = rechazada
    end
    API->>Cola: Encola un correo por persona
    API-->>IN: Resultado de la validación
    Cola->>P: Inspección Completada o Resultados Pendientes
```

### Etapa 7: cierre

No existe un campo ni una acción para cerrar la inspección. Se considera terminada cuando ningún hallazgo sigue en `Pendiente`. Al aprobar el último, quienes tengan todos sus hallazgos cerrados reciben **Inspección Completada**.

### Etapa 8: reporte

Cualquier usuario con acceso a la inspección puede descargar el Excel con `GET /inspecciones/{local_id}/template`. Se genera sobre la plantilla `public/inspecciones_internas.xlsx`, con los datos, las firmas, los hallazgos y sus estados.

### Estados

Estado de un hallazgo que requiere levantamiento:

```mermaid
stateDiagram-v2
    [*] --> SinFoto: Hallazgo Pendiente
    SinFoto --> EnRevision: Se sube la foto final
    EnRevision --> Ejecutado: Inspector aprueba
    EnRevision --> Rechazada: Inspector rechaza
    Rechazada --> EnRevision: Se sube otra foto
    Ejecutado --> [*]
```

| Situación | `estado` | `foto_final_estado` |
|---|---|---|
| Sin foto | `Pendiente` | `null` |
| En revisión | `Pendiente` | `pendiente` |
| Rechazada | `Pendiente` | `rechazada` |
| Ejecutado | `Ejecutado` | `aprobada` |
| No requiere levantamiento | `Cumplimiento` o `Buena Práctica` | `null` |

La API también acepta `En Proceso` y `Cerrado`, pero la interfaz no los ofrece.

La inspección no guarda un estado propio. La lista lo deriva de sus hallazgos, en este orden: si alguno está `Pendiente`, es `Pendiente`; si no, si alguno está en `Cumplimiento`, es `Cumplimiento`; si no, si alguno está `Ejecutado`, es `Ejecutado`. En cualquier otro caso muestra `Pendiente`.

### Notificaciones del flujo

| Evento | Aviso | Quién lo recibe |
|---|---|---|
| Se sincroniza una inspección | Ninguno | Nadie |
| Se pulsa la campana | Correo | Responsables, responsables de levantamiento y visores de toda la inspección |
| Se sube la foto final | Ninguno | Nadie |
| Se aprueba o rechaza la foto final | Correo automático | Responsable, responsables de levantamiento y visores de ese hallazgo |
| Vence la fecha límite | Ninguno | Nadie |
| Se detecta un conflicto | Alerta en la app | Quien intentó sincronizar |
| Falla la sincronización | Aviso en la app | Quien intentó sincronizar |

Los inspectores y el creador no reciben correos, salvo que además tengan alguno de esos papeles en un hallazgo.

### Reglas de envío

**Tipo de correo.** Es **Inspección Completada** si todos los hallazgos de la persona están en `Ejecutado`, `Cerrado`, `Cumplimiento` o `Buena Práctica`. Si no, es **Resultados Pendientes**, con un botón a `FRONTEND_URL/mis-inspecciones/{id}`. El asunto incluye el número de registro y la empresa.

**Cuándo no se envía:**

| Situación | Campana | Envío automático | Registro |
|---|---|---|---|
| La persona no tiene `correo_empresa` | No se envía | No se envía | Ninguno |
| Tiene un hallazgo con foto en revisión | No se envía | No se envía | `omitted` |
| Tiene un hallazgo con `foto_final_estado` en `null` | **Sí se envía** | No se envía | `omitted` en el automático |

Esta última diferencia permite que la campana avise antes de que exista cualquier foto. También tiene un efecto no deseado, descrito en [Brechas del flujo](#brechas-del-flujo).

**Entrega.** Cada destinatario se retrasa `MAIL_NOTIFICATION_DELAY_SECONDS` respecto al anterior, y el job hace hasta 3 intentos. Con `QUEUE_CONNECTION=sync`, el valor actual, el correo sale dentro de la misma petición, sin retraso ni reintentos. Para que ambos funcionen hacen falta una cola real y un worker.

Los estados en `notification_logs` son `queued`, `sent`, `retrying`, `error` y `omitted`.

### Casos especiales

| Caso | Comportamiento |
|---|---|
| Se asigna personal sin conexión | No se comprueba correo ni cuenta. Esa persona puede quedar sin correo o sin acceso |
| La persona omite la configuración de acceso | Se quita de la selección |
| Dos personas editan la misma inspección | La segunda recibe un [conflicto](#conflictos) y elige qué versión conservar |
| Se aprueba una foto mientras otro dispositivo edita sin conexión | Sube la `version`, así que ese dispositivo recibirá un conflicto |
| Un hallazgo no tiene personas asignadas | Nadie recibe correo por él |
| Se elimina una inspección | Exige `inspecciones.delete`. Es un borrado lógico que se propaga a los demás dispositivos |
| Un usuario `Personal` abre un hallazgo | **Mis Inspecciones** solo muestra aquellos en los que participa |

### Brechas del flujo

Son comportamientos actuales que conviene decidir o corregir:

| Brecha | Efecto | Dónde está |
|---|---|---|
| Sin recordatorios | Vencer la fecha límite no tiene consecuencias en el sistema | No hay tarea programada |
| Fecha límite oculta | Ni el correo ni **Mis Inspecciones** muestran `fecha_cierre`, así que el rol `Personal` no ve su plazo | `notificacion-inspeccion.blade.php` y `mi-inspeccion-detalle` |
| Primer aviso manual | Si nadie pulsa la campana, las personas asignadas no reciben correo | `SyncController` no notifica |
| Correo automático omitido | Quien también tenga un hallazgo sin foto final no recibe el aviso. Incluye `Cumplimiento` y `Buena Práctica`, que nunca tendrán esa foto | `enviarNotificacionesInspeccionParaPersonal` |
| Responsable sin permiso de subida | La app muestra **Subir foto** al responsable directo, pero la API solo acepta responsables de levantamiento y responde 403 | `mi-inspeccion-detalle` y `subirFotoFinal` |
| Hallazgo sin responsable de levantamiento | Nadie puede subir la foto desde la app | `subirFotoFinal` |
| Cierre sin evidencia | Desde el formulario se puede cambiar el estado a `Ejecutado` sin foto ni validación, y sin aviso | `inspeccion-form` |
| Autovalidación | Quien es inspector y responsable de levantamiento puede aprobar su propia foto | `aprobarFotoFinal` |
| Administrador sin botones | La API le permite validar, pero la app solo muestra los botones a los inspectores asignados | `esInspector` en la app |
| Cuentas nuevas sin aviso | El usuario creado en el paso 1.4 no recibe un correo de bienvenida y tiene una contraseña aleatoria. Debe entrar con Microsoft | `PersonalController::asegurarAccesoSistema` |
| Rechazo sin motivo | El responsable puede recibir un rechazo sin saber qué corregir, porque el motivo es opcional y el formulario no lo pide | `validarFoto` y `aprobarFoto` |
| Estado derivado incompleto | Una inspección solo con `Buena Práctica` aparece como `Pendiente` | `getEstadoInspeccion` |
| Foto inicial sin pantalla | La ruta `foto-inicial/aprobar` existe, pero ninguna pantalla la usa | `FotoApprovalController::aprobarFotoInicial` |

## 6. Sincronización

El detalle está en [OFFLINE_FIRST.md](OFFLINE_FIRST.md). Esta sección resume el diseño.

### Ciclo

Corre cada 5 minutos, al recuperar la conexión y con el botón **Sincronizar**.

```mermaid
sequenceDiagram
    participant App
    participant IDB as IndexedDB
    participant API
    App->>IDB: Lee inspecciones pendientes
    loop Una por inspección
        App->>App: Reduce fotos
        App->>API: POST /sync/inspecciones (con version)
        alt Aceptada
            API-->>App: sincronizados + version nueva
            App->>IDB: Marca como sincronizada
        else Conflicto
            API-->>App: conflict + server_version
            App->>IDB: Guarda sync_conflict y conserva los cambios
        end
    end
    App->>API: GET /sync/catalogos (una vez por hora, con huellas)
    API-->>App: Solo catálogos cambiados
    App->>API: GET /sync/inspecciones?ultima_sincronizacion=cursor
    API-->>App: Solo inspecciones cambiadas + timestamp
    App->>IDB: Guarda y avanza el cursor
```

### Envío

Se envía una inspección por petición, para aislar fallos y no acumular fotos en una sola solicitud.

| Respuesta | Comportamiento |
|---|---|
| Sin conexión o tiempo agotado | Se detiene; sigue pendiente |
| 401 | Se detiene, limpia la sesión y conserva los datos |
| 429 | Se detiene y reintenta en el siguiente ciclo |
| 413 u otro rechazo | Registra `sync_error` y sigue con las demás |
| Conflicto | Registra `sync_conflict` y deja de reenviarla |

### Descarga de inspecciones

Es incremental. Tres decisiones evitan perder cambios:

- **Filtra por `server_updated_at`**, no por `updated_at`, porque esa fecha no cambia al aprobar una foto ni al modificar relaciones.
- **El cursor es el `timestamp` del servidor**, tomado antes de consultar, y solo avanza si todo termina bien.
- **El servidor repite 5 minutos** (`MARGEN_DESCARGA_MINUTOS`), para no perder transacciones que confirmaron tarde.

La descarga es completa al iniciar sesión, si no hay inspecciones locales, una vez al día y con el botón **Sincronizar**. Así se cubre lo que un cursor no detecta, como un cambio de rol. Una inspección local pendiente nunca se sobrescribe.

> **Importante:** toda escritura que cambie una inspección o sus relaciones debe pasar por los modelos o llamar a `Inspeccion::marcarCambio()`. Si se escribe por SQL directo, los dispositivos no lo verán hasta la siguiente descarga completa.

### Catálogos

Usan una huella de contenido, no un cursor, porque sus registros también desaparecen al desactivarse. El servidor compara la huella de cada catálogo y devuelve solo los que cambiaron, cada uno completo. Si una pantalla de mantenimiento reescribe un catálogo local, llama a `invalidarVersionesCatalogos()`.

### Conflictos

La app envía la `version` sobre la que trabajó. Si no coincide con la del servidor, hay conflicto. No se comparan relojes, porque un dispositivo con la hora incorrecta produciría conflictos falsos o sobrescribiría trabajo ajeno.

Nunca se descartan cambios sin preguntar. El usuario elige **Conservar la mía** o **Usar la del servidor**, por inspección completa. Las copias locales sin `version` usan la comparación de fechas anterior hasta recibirla en una descarga.

### Borrados

Se usa borrado lógico. Los avisos solo contienen `local_id` y `deleted_at`, y llegan a todos los usuarios, porque cualquier participante puede tener una copia local.

## 7. Fotos

```mermaid
flowchart LR
    C[Cámara] --> R[ImageService: máximo 1600 px, JPEG 0.75]
    R --> L[(IndexedDB)]
    L -->|sincronización| V[ImageHelper: valida el contenido]
    V --> D[(Disco fotos, privado)]
    D --> G["GET /fotos?path=..."]
    G -->|token + acceso a la inspección| B[FotoService: URL local]
    B --> I[Etiqueta img, pipe fotoPrivada]
```

- **Validación:** el tipo se obtiene del contenido real, con un máximo de 10 MB. Solo se aceptan JPEG, PNG y WebP.
- **Almacenamiento:** disco `fotos` en `storage/app/fotos`, sin URL pública.
- **Acceso:** `FotoController` busca el resultado dueño de la ruta y exige que el usuario pueda ver esa inspección. Responde 404 en cualquier otro caso, para no revelar qué fotos existen.
- **Límite propio:** 300 peticiones por minuto, porque una inspección puede tener muchas fotos.
- **En memoria:** la app guarda las fotos descargadas hasta cerrar sesión.

Se descartaron las URLs firmadas porque un aviso de seguridad abierto de Laravel 10 afecta a ese mecanismo. El comando `photos:make-private` mueve fotos antiguas al disco privado.

## 8. Seguridad

| Tema | Medida |
|---|---|
| Autenticación | Tokens Sanctum que vencen a los 30 días (`SANCTUM_EXPIRATION`) |
| Fuerza bruta | 5 intentos por minuto por correo e IP, y 30 por IP |
| Límite general | 60 peticiones por minuto por usuario |
| Permisos | Middleware `permission`, que acepta varios permisos separados por coma |
| Inspecciones | Scope `Inspeccion::visiblePara($user)` para plantilla, historial y fotos |
| Cuentas | Cambiar correos, vincular o reasignar exige `personal.manage` |
| Errores | Con `APP_DEBUG=false` no se expone el detalle; va al log con `detalleError()` |
| CORS | Orígenes explícitos en `config/cors.php`, incluido `https://localhost` para Android |
| Secretos | Solo en `.env`, incluida `ADMIN_INITIAL_PASSWORD` |

Las comprobaciones del frontend solo mejoran la experiencia. La seguridad real está en la API.

## 9. Notificaciones

Los correos los envía `NotificationService` mediante `SendInspeccionNotificationEmailJob`, con la plantilla `resources/views/emails/notificacion-inspeccion.blade.php`. Cada envío queda en `notification_logs`. Los eventos, destinatarios y reglas están en [Notificaciones del flujo](#notificaciones-del-flujo) y [Reglas de envío](#reglas-de-envío).

Las notificaciones push **no están operativas**: ver [PUSH_NOTIFICATIONS.md](PUSH_NOTIFICATIONS.md). Mientras tanto, `notification_logs` registra un error de push por persona. Es esperado.

## 10. Pruebas

```bash
php vendor/bin/phpunit                                # Backend
node --test tests/*.cjs                               # Lógica del frontend
cd frontend && npx tsc --noEmit -p tsconfig.app.json  # Tipos
```

| Archivo | Cubre |
|---|---|
| `tests/Feature/SecurityHardeningTest.php` | Permisos, fotos, login, tokens, seeders, descarga y conflictos |
| `tests/sync-inspecciones.test.cjs` | Envío, descarga, catálogos y conflictos |
| `tests/foto-service.test.cjs` | Descarga y caché de fotos |
| `tests/auth-interceptor.test.cjs` | Sesión vencida |
| `tests/empresa-cache.test.cjs` | Copia local de empresas |

PHPUnit usa SQLite en memoria con un esquema mínimo propio. Si agregas columnas que la lógica usa, agrégalas también a `setUp()`. Las pruebas de Node transpilan el TypeScript y simulan las dependencias.

## 11. Decisiones de diseño

| Decisión | Motivo | Alternativa descartada |
|---|---|---|
| Guardar primero en el dispositivo | El trabajo en campo no puede depender de la red | App solo en línea |
| Una inspección por petición | Aísla fallos y limita el tamaño | Enviar lotes |
| `version` para conflictos | No depende de relojes | Comparar fechas |
| El usuario resuelve los conflictos | No se pierde trabajo sin avisar | Gana el último, o fusión por campo |
| `server_updated_at` propia | Cubre resultados y relaciones | Usar `updated_at` |
| Huella por catálogo | Detecta bajas y cambios directos | Cursor por tabla |
| Scroll infinito local | Mantiene el trabajo sin conexión | Paginar en el servidor |
| Fotos por la API | Permite comprobar permisos | URLs firmadas |
| Sin correo al inspector por cada foto | Evita saturar su bandeja. A cambio, una foto puede esperar hasta que abra la inspección | Un correo por cada foto subida |

## 12. Límites conocidos y pendientes

| Tema | Estado |
|---|---|
| Flujo de inspección | Ver [Brechas del flujo](#brechas-del-flujo) |
| Notificaciones push | No operativas; falta migrar a FCM HTTP v1 y configurar Firebase |
| Laravel 10 | Avisos de seguridad sin parche en esa versión; se resuelven con Laravel 12 o con la migración |
| Pérdida de acceso | Quien deja de tener acceso conserva su copia local |
| Dispositivo compartido | Cerrar sesión no borra IndexedDB, así que los datos locales siguen en el dispositivo |
| Fotos sin conexión | Las ya sincronizadas solo se ven si se abrieron en esa sesión |
| Conflictos | Se resuelven por inspección completa, sin fusión por campo |
| Permisos de Supervisor | Mezcla `.manage` con `.create` y `.update`; se define en la migración |
| Código heredado | Rutas de `registros` y `POST /upload/foto`, y permisos de materiales y lotes |
| Datos personales | El catálogo de personal incluye el DNI, porque el buscador de inspectores lo usa |
| Migraciones | Falta comprobar que corren en una base vacía |
| CI | Las pruebas aún se ejecutan a mano |

## 13. Migración a C#

El backend se reescribirá en C#. El frontend y su contrato con la API pueden conservarse. Hay que mantener:

- **Contrato de sincronización:** `local_id`, `version`, `ultima_sincronizacion`, `timestamp`, `versiones`, `sincronizados`, `errores`, `conflict`, `server_version` y `forbidden`.
- **Regla central:** cualquier cambio en una inspección o sus relaciones sube `version` y actualiza `server_updated_at`.
- **Acceso a fotos** por `GET /fotos` y comprobación de la inspección.
- **Formato de respuesta** con `success`, `data` y `message`.

Y conviene definir desde el inicio un único modelo de permisos, en vez de copiar la mezcla actual.

## Documentos relacionados

| Documento | Para qué |
|---|---|
| [MANUAL_USUARIO.md](MANUAL_USUARIO.md) | Uso del sistema |
| [INSTALACION.md](INSTALACION.md) | Entorno local |
| [DEPLOYMENT_GUIDE.md](DEPLOYMENT_GUIDE.md) | Producción |
| [BACKEND_API.md](BACKEND_API.md) | Todas las rutas y sus permisos |
| [AUTH_API.md](AUTH_API.md) | Login, tokens y sesiones |
| [PERMISOS.md](PERMISOS.md) | Permisos y roles |
| [OFFLINE_FIRST.md](OFFLINE_FIRST.md) | Detalle de la sincronización |
| [PUSH_NOTIFICATIONS.md](PUSH_NOTIFICATIONS.md) | Estado de las notificaciones push |
| [COMANDOS.md](COMANDOS.md) | Comandos del proyecto |

## Historial de cambios

| Versión | Fecha | Cambios |
|---|---|---|
| 1.1 | 06/11/2026 | Flujo de inspección detallado: actores, etapas, estados, notificaciones, casos especiales y brechas |
| 1.0 | 06/11/2026 | Primera versión |
