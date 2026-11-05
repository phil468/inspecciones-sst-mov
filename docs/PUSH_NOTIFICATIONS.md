# Notificaciones push

> **Estado: no operativo.** El código de registro y envío existe, pero falta configurar Firebase y migrar el envío a la API actual. Los correos no dependen de esto y funcionan por separado.

## Qué falta

1. **Migrar el envío.** `PushNotificationService` llama a `https://fcm.googleapis.com/fcm/send` con `FCM_SERVER_KEY`. Esa API Legacy de Firebase fue retirada por Google. Hay que usar la API HTTP v1, que se autentica con una cuenta de servicio de Google.
2. **Configurar Firebase.** Crear el proyecto y registrar la app Android con el identificador `pe.movitecnica.inspeccionessst`.
3. **Agregar `google-services.json`** en `frontend/android/app/`. Hoy no existe, y sin él Gradle no aplica el plugin de Google Services.
4. **Mover la credencial a `config/services.php`.** El servicio lee `env('FCM_SERVER_KEY')` directamente, lo que devuelve `null` si se usa `php artisan config:cache`.
5. **Probar el flujo completo** en un celular real.

La app solo tiene proyecto Android. iOS necesitaría agregar `@capacitor/ios` y su propia configuración.

## Cómo funciona

1. Al iniciar sesión, la app pide permiso y obtiene un token del dispositivo con `@capacitor/push-notifications`.
2. `PushNotificationService` del frontend lo registra en `POST /push-notifications/register`.
3. El backend lo guarda en `push_notification_tokens`, con `user_id`, `token`, `platform`, `device_id`, `active` y `last_used_at`.
4. Al completar una inspección, el backend agrupa los hallazgos por responsables de levantamiento, visores y responsables generales.
5. Para cada persona envía el correo, busca el usuario vinculado por `personal_id` y envía el push a sus dispositivos activos.
6. Si la app está abierta, se muestra un aviso local. Si está cerrada, aparece la notificación del sistema.
7. Al tocarla, `handleNotificationTap()` abre la inspección indicada en `data.inspeccion_id`.

## Endpoints

Todos requieren autenticación.

| Método | Ruta | Uso |
|---|---|---|
| POST | `/api/v1/push-notifications/register` | Registrar un token |
| POST | `/api/v1/push-notifications/deactivate` | Desactivar un token |
| GET | `/api/v1/push-notifications/tokens` | Ver los tokens del usuario |
| POST | `/api/v1/push-notifications/test` | Enviar una notificación de prueba |

## Fotos y notificaciones

Las notificaciones forman parte del seguimiento de fotos. Lo gestionan `FotoApprovalController` y las rutas `/api/v1/resultados/{id}/...`:

- Los inspectores aprueban o rechazan las fotos iniciales y finales.
- Pueden subir la foto final los inspectores y los responsables de levantamiento.
- Los visores y los responsables generales solo consultan.

## Limpieza de tokens

Los tokens sin uso se pueden eliminar desde el servicio:

```php
app(App\Services\PushNotificationService::class)->cleanInactiveTokens(30);
```

Esta limpieza no está programada todavía.

## Si no llegan las notificaciones

| Síntoma | Qué revisar |
|---|---|
| El token no se registra | Permisos del dispositivo, conexión y `google-services.json` |
| Hay token, pero no llega nada | `storage/logs/laravel.log` y la migración a la API HTTP v1 |
| Aviso `FCM_SERVER_KEY no configurada` | La variable en `.env`, o que `config:cache` la esté ocultando |
| No abre la inspección al tocarla | `data.inspeccion_id` en el mensaje y `handleNotificationTap()` |

## Seguridad

- La credencial de Firebase solo debe estar en el servidor, nunca en el frontend ni en el repositorio.
- Para volúmenes altos, envía las notificaciones desde una cola.
