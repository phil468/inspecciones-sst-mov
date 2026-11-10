# API

Referencia de las rutas de la API, generada desde `php artisan route:list`. La URL base es `/api/v1`. Para ver el estado actual, ejecuta `php artisan route:list --path=api`.

## Convenciones

- Las peticiones autenticadas usan `Authorization: Bearer {token}`. Ver [AUTH_API.md](AUTH_API.md).
- Las respuestas incluyen `success` y, según el caso, `data`, `message` y `pagination`.
- La API admite 60 peticiones por minuto por usuario. El login tiene su propio límite.

En la columna **Acceso**:

- **Pública:** no requiere token.
- **Autenticado:** requiere token, sin un permiso declarado en la ruta. Algunas acciones validan permisos dentro del controlador, como la sincronización y el acceso de personal.
- **`permiso`:** la ruta exige ese permiso. Si hay varios separados por coma, basta con tener uno.

## Autenticación

| Método | Ruta | Acceso |
|---|---|---|
| POST | `/auth/check-permission` | Autenticado |
| POST | `/auth/login` | Pública |
| POST | `/auth/logout` | Autenticado |
| POST | `/auth/logout-all` | Autenticado |
| GET | `/auth/me` | Autenticado |
| GET | `/auth/microsoft` | Pública |
| GET | `/auth/microsoft/callback` | Pública |
| GET | `/auth/session` | Pública |
| GET | `/user` | Autenticado |

## Sincronización

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/sync/catalogos` | Autenticado |
| GET | `/sync/inspecciones` | Autenticado |
| POST | `/sync/inspecciones` | Autenticado |
| POST | `/sync/inspecciones/delete` | Autenticado |
| GET | `/sync/inspecciones/deleted` | Autenticado |
| GET | `/sync/inspecciones/show/{local_id}` | Autenticado |
| GET | `/sync/registros` | Autenticado |
| POST | `/sync/registros` | Autenticado |
| GET | `/sync/status` | Autenticado |

## Inspecciones

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/inspecciones` | Autenticado |
| POST | `/inspecciones` | `inspecciones.create` |
| DELETE | `/inspecciones/{id}` | `inspecciones.delete` |
| GET | `/inspecciones/{id}` | Autenticado |
| PUT | `/inspecciones/{id}` | `inspecciones.update` |
| POST | `/inspecciones/{id}/notificar` | Autenticado |
| GET | `/inspecciones/{local_id}/template` | Autenticado |

## Resultados y fotos

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/fotos` | Autenticado |
| GET | `/resultados/{id}/aprobaciones` | Autenticado |
| POST | `/resultados/{id}/foto-final` | Autenticado |
| POST | `/resultados/{id}/foto-final/aprobar` | Autenticado |
| POST | `/resultados/{id}/foto-final/validar` | Autenticado |
| POST | `/resultados/{id}/foto-inicial/aprobar` | Autenticado |

## Notificaciones

| Método | Ruta | Acceso |
|---|---|---|
| POST | `/notificaciones/masivas` | Autenticado |
| POST | `/push-notifications/deactivate` | Autenticado |
| POST | `/push-notifications/register` | Autenticado |
| POST | `/push-notifications/test` | Autenticado |
| GET | `/push-notifications/tokens` | Autenticado |

## Personal

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/personal` | Autenticado |
| POST | `/personal` | `personal.manage` |
| POST | `/personal/sync-from-api` | `personal.sync` |
| GET | `/personal/sync-status` | `personal.sync` |
| DELETE | `/personal/{id}` | `personal.manage` |
| GET | `/personal/{id}` | Autenticado |
| PUT | `/personal/{id}` | `personal.manage` |
| POST | `/personal/{id}/asegurar-acceso` | Autenticado |
| POST | `/personal/{id}/marcar-cesado` | `personal.manage` |
| POST | `/personal/{id}/reactivar` | `personal.manage` |
| GET | `/personal/{id}/validar-notificacion` | Autenticado |

## Empresas

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/empresas` | Autenticado |
| POST | `/empresas` | `empresas.manage` |
| DELETE | `/empresas/{id}` | `empresas.manage` |
| GET | `/empresas/{id}` | Autenticado |
| PUT | `/empresas/{id}` | `empresas.manage` |

## Sedes (`fundos`)

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/fundos` | Autenticado |
| POST | `/fundos` | `fundos.manage` |
| DELETE | `/fundos/{id}` | `fundos.manage` |
| GET | `/fundos/{id}` | Autenticado |
| PUT | `/fundos/{id}` | `fundos.manage` |

## Áreas

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/areas` | Autenticado |
| POST | `/areas` | `areas.manage` |
| DELETE | `/areas/{id}` | `areas.manage` |
| GET | `/areas/{id}` | Autenticado |
| PUT | `/areas/{id}` | `areas.manage` |

## Cargos

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/cargos` | Autenticado |
| POST | `/cargos` | `cargos.manage` |
| DELETE | `/cargos/{id}` | `cargos.manage` |
| GET | `/cargos/{id}` | Autenticado |
| PUT | `/cargos/{id}` | `cargos.manage` |

## Campañas

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/campanias` | Autenticado |
| POST | `/campanias` | `campanias.manage` |
| DELETE | `/campanias/{id}` | `campanias.manage` |
| GET | `/campanias/{id}` | Autenticado |
| PUT | `/campanias/{id}` | `campanias.manage` |

## Usuarios

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/users` | `users.manage` |
| GET | `/users/estadisticas` | `users.manage` |
| GET | `/users/{id}` | `users.manage` |
| PUT | `/users/{id}` | `users.manage` |
| POST | `/users/{id}/assign-role` | `users.manage` |
| POST | `/users/{id}/remove-role` | `users.manage` |
| POST | `/users/{id}/toggle-active` | `users.manage` |
| GET | `/usuarios` | `usuarios.view,users.manage` |
| POST | `/usuarios` | `users.manage` |
| DELETE | `/usuarios/{id}` | `users.manage` |
| GET | `/usuarios/{id}` | `usuarios.view,users.manage` |
| PUT | `/usuarios/{id}` | `users.manage` |
| POST | `/usuarios/{id}/roles` | `users.manage` |
| DELETE | `/usuarios/{id}/roles/{roleId}` | `users.manage` |

## Roles y permisos

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/permisos` | `roles.view,roles.manage` |
| GET | `/roles` | `roles.view,roles.manage,users.manage` |
| POST | `/roles` | `roles.manage` |
| DELETE | `/roles/{id}` | `roles.manage` |
| GET | `/roles/{id}` | `roles.view,roles.manage,users.manage` |
| PUT | `/roles/{id}` | `roles.manage` |

## Registros (heredado)

Rutas del sistema anterior. No forman parte del flujo de inspecciones.

| Método | Ruta | Acceso |
|---|---|---|
| GET | `/registros` | Autenticado |
| POST | `/registros` | Autenticado |
| GET | `/registros/estadisticas` | Autenticado |
| DELETE | `/registros/{id}` | Autenticado |
| GET | `/registros/{id}` | Autenticado |
| PUT | `/registros/{id}` | Autenticado |

## Sincronización de inspecciones

`POST /sync/inspecciones` recibe `inspecciones` con un elemento por petición desde la app. Cada elemento incluye la `version` sobre la que trabajó:

```json
{
  "success": true,
  "data": {
    "sincronizados": [{ "local_id": "...", "server_id": 50, "version": 7 }],
    "duplicados": [],
    "errores": []
  }
}
```

Crear exige `inspecciones.create` y actualizar exige `inspecciones.update`. Una inspección sin permiso vuelve en `errores` con `forbidden: true`. Un conflicto vuelve con `conflict: true` y `server_version`.

El detalle está en [OFFLINE_FIRST.md](OFFLINE_FIRST.md).
