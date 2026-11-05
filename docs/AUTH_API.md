# Autenticación

La API usa tokens de Laravel Sanctum. Se obtienen con correo y contraseña, o con una cuenta de Microsoft. Todas las rutas están bajo `/api/v1`.

Las peticiones autenticadas envían el token en una cabecera:

```http
Authorization: Bearer {token}
Accept: application/json
```

En el frontend, `auth.interceptor.ts` agrega el token de forma automática.

## Login con correo y contraseña

```http
POST /api/v1/auth/login
Content-Type: application/json

{ "email": "usuario@example.com", "password": "..." }
```

Respuesta correcta:

```json
{
  "success": true,
  "data": {
    "user": { "id": 1, "name": "...", "roles": [] },
    "token": "..."
  },
  "message": "Login exitoso"
}
```

| Código | Significado |
|---|---|
| 401 | Credenciales incorrectas |
| 403 | Usuario inactivo |
| 422 | Datos inválidos |
| 429 | Demasiados intentos |

El login admite 5 intentos por minuto por correo e IP, y 30 por minuto por IP.

## Login con Microsoft

1. El frontend pide la URL con `GET /auth/microsoft`. Puede enviar un `returnUrl`, que solo se acepta si es una ruta relativa o pertenece a `FRONTEND_URL`.
2. El usuario inicia sesión en Microsoft.
3. Microsoft vuelve a `GET /auth/microsoft/callback`, donde el backend crea o enlaza el usuario y genera el token.
4. El backend redirige a `{FRONTEND_URL}/auth/callback?session={clave}`. El token no viaja en la URL.
5. El frontend canjea la clave con `GET /auth/session?session={clave}`. La clave dura 5 minutos y solo sirve una vez.

Un usuario nuevo recibe el rol `Personal`. Si está inactivo, vuelve al login con `error=usuario_inactivo`.

## Sesión

| Método | Ruta | Uso |
|---|---|---|
| GET | `/auth/me` | Usuario actual con roles y permisos |
| POST | `/auth/logout` | Revoca el token actual |
| POST | `/auth/logout-all` | Revoca todos los tokens del usuario |
| POST | `/auth/check-permission` | Comprueba un permiso, enviado en `permission` |

## Caducidad del token

Los tokens vencen a los 30 días de iniciar sesión. El plazo se define en minutos con `SANCTUM_EXPIRATION` y no se renueva con el uso. La tarea programada `sanctum:prune-expired` borra los tokens vencidos a diario.

Con un token vencido, la API responde 401. Entonces la app:

1. Limpia la sesión local, sin volver a llamar al servidor.
2. Lleva al usuario al login.
3. Conserva las inspecciones pendientes, que se envían tras iniciar sesión otra vez.

Sin conexión la app sigue funcionando, aunque el token haya vencido. El vencimiento se nota al reconectarse.

## Errores

Los errores siguen este formato:

```json
{ "success": false, "message": "Descripción para el usuario" }
```

Con `APP_DEBUG=true`, los errores internos incluyen el detalle en `error`. Con `APP_DEBUG=false`, el campo llega vacío y el detalle queda en `storage/logs/laravel.log`.

## Fotos

Las fotos no tienen URL pública. Se piden con `GET /fotos?path={ruta}` y el token de la sesión. La API solo las entrega a quien puede ver la inspección y responde 404 en cualquier otro caso. En el frontend se usa el pipe `fotoPrivada`:

```html
<img [src]="(ruta | fotoPrivada | async) ?? ''" alt="Foto" />
```

Los permisos se describen en [PERMISOS.md](PERMISOS.md).
